using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hitbench.Core.Entities;
using Hitbench.Services;
using Hitbench.Services.FileSystem;
using Hitbench.Services.Ui;
using Hitbench.Services.Dialogs;
using Hitbench.Services.ProjectFiles;
using Hitbench.Services.ProjectHistory;
using Hitbench.Resources.Messages;
using CommunityToolkit.Mvvm.Messaging;
using System.Collections.ObjectModel;
using System.IO;

using Hitbench.Core.Constants;
using Hitbench.Resources.DataModels;

namespace Hitbench.ViewModels.Shell;

public partial class WorkstationPageVM
{
    private void RegisterKeyMappingMessages()
    {
        if (messenger is null) return;
        messenger.Register<OHsClearInstrumentalKeyMappingsRequestedMessage>(this, (_, m) => m.Reply(ClearInstrumentKeyMappingsAsync(m)));
        messenger.Register<SetInstrumentalKeyMappingRequestedMessage>(this, (_, m) => MapInstrumentKey(m));
        messenger.Register<SetInstrumentalKeyMappingsRequestedMessage>(this, (_, m) => MapInstrumentKeys(m));
        messenger.Register<InstrumentalSampleInUseRequestMessage>(this, (_, m) => CheckInstrumentalSampleReferences(m));
        messenger.Register<InstrumentalMappingEditRequestedMessage>(this, (_, request) =>
        {
            if (ActiveInstrument(request.Context) is not { } track || CreateSampleTransaction() is not { } transaction) return;
            if (request.Revision != instrumentRevision)
            {
                transaction.Dispose();
                request.Reply(Task.FromResult(0));
                return;
            }
            request.Reply(CommitInstrumentalMappingEditAsync(request, track, transaction));
        });
    }

    private async Task<int> CommitInstrumentalMappingEditAsync(InstrumentalMappingEditRequestedMessage request,
        InstrumentalTrack track, ProjectSampleTransaction transaction)
    {
        using (transaction)
        {
            var path = request.Context.ProjectPath;
            var token = request.CancellationToken;
            var oldFolder = track.FolderName;
            var reserved = tracks.OfType<InstrumentalTrack>().Where(item => item != track)
                .Select(item => item.FolderName).Append(OHsDefaultSamples.FolderName).ToArray();
            var folder = oldFolder.Length > 0 ? oldFolder : SampleFileService.AllocateFolder(path, track.Name, "", reserved);
            var before = new Dictionary<string, string>(track.KeyFiles, StringComparer.Ordinal);
            var after = new Dictionary<string, string>(before, StringComparer.Ordinal);
            var failures = new List<string>();
            var accepted = new HashSet<string>();
            foreach (var (key, source) in request.Sources)
            {
                if (token.IsCancellationRequested) break;
                if (!InstrumentalKeys.TryGetIndex(key, out _)) continue;
                try
                {
                    string next;
                    if (request.Picked)
                    {
                        var destination = folder + "/" + Path.GetFileName(source);
                        var persisted = before.GetValueOrDefault(key)?.Replace('\\', '/');
                        var allowReplace = string.Equals(persisted, destination, StringComparison.OrdinalIgnoreCase) &&
                            !reserved.Contains(oldFolder, StringComparer.OrdinalIgnoreCase) &&
                            SampleFileService.IsTrackOwnedAudioPath(destination, oldFolder) &&
                            !IsMappingSampleReferenced(destination, track, key, after) &&
                            (!request.Bulk || !SampleFileService.IsSelectedKeyImportSource(path, destination, request.Sources.Values));
                        next = await transaction.StageNamedKeySampleAsync(destination, source, allowReplace, token);
                    }
                    else
                    {
                        if (SamplePaths.GetRelativePathError(source) is { } error) throw new ArgumentException(error);
                        next = folder + "/" + Path.GetFileName(source);
                        var known = availableSamples.FirstOrDefault(name => string.Equals(name, next, StringComparison.OrdinalIgnoreCase)) ??
                            availableSamples.FirstOrDefault(name => string.Equals(name, source, StringComparison.OrdinalIgnoreCase));
                        if (known is not null)
                            next = string.Equals(known, next, StringComparison.OrdinalIgnoreCase) ? known :
                                await transaction.StageImportAsync(SamplePaths.Resolve(path, known), token, folder);
                    }
                    after[key] = next;
                    accepted.Add(key);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception error) { failures.Add($"{key}: {error.Message}"); }
            }
            if (accepted.Count == 0)
            {
                if (failures.Count > 0) throw new IOException(string.Join(Environment.NewLine, failures));
                return 0;
            }
            if (ActiveInstrument(request.Context) != track || request.Revision != instrumentRevision) return 0;
            foreach (var key in accepted)
                if (before.GetValueOrDefault(key) is { } replaced && !string.Equals(replaced, after[key], StringComparison.OrdinalIgnoreCase) &&
                    !reserved.Contains(oldFolder, StringComparer.OrdinalIgnoreCase) &&
                    SampleFileService.IsTrackOwnedAudioPath(replaced, oldFolder) &&
                    !IsMappingSampleReferenced(replaced, track, key, after))
                    await transaction.StageFileAsync(replaced, null, CancellationToken.None);

            await transaction.StageFolderIfMissingAsync(folder, CancellationToken.None);
            var changes = transaction.GetChanges();
            if (!changes.HasChanges && oldFolder == folder && before.OrderBy(pair => pair.Key).SequenceEqual(after.OrderBy(pair => pair.Key)))
            {
                changes.Release();
                return accepted.Count;
            }

            var entry = new ProjectHistoryEntry([MappingHistoryChange(track, oldFolder, before, folder, after)], Files: changes);
            if (!await CommitFileBackedProjectEditAsync(entry, CancellationToken.None)) return 0;
            if (failures.Count > 0) ErrorMessage = string.Join(Environment.NewLine, failures);
            return accepted.Count;
        }
    }

    private bool IsMappingSampleReferenced(string name, InstrumentalTrack edited, string key,
        IReadOnlyDictionary<string, string> pendingMappings)
    {
        bool Match(string? path) => string.Equals(path?.Replace('\\', '/'), name, StringComparison.OrdinalIgnoreCase);
        return Project is { } project &&
            (Match(project.NormalHitNormalPath) || Match(project.SoftHitNormalPath) || Match(project.DrumHitNormalPath) ||
             tracks.Any(track => Match(track.SelectedSampleFileName) || track.Samples.Any(sample => Match(sample.FileName)) ||
                track is InstrumentalTrack instrumental &&
                (instrumental == edited ? pendingMappings.Where(pair => pair.Key != key) : instrumental.KeyFiles).Any(pair => Match(pair.Value))));
    }

    private ProjectHistoryChange MappingHistoryChange(InstrumentalTrack track,
        string beforeFolder, IReadOnlyDictionary<string, string> before, string afterFolder, IReadOnlyDictionary<string, string> after) =>
        new(undo =>
        {
            var expected = undo ? after : before;
            if (!tracks.Contains(track) || track.FolderName != (undo ? afterFolder : beforeFolder) ||
                track.KeyFiles.Count != expected.Count || expected.Any(pair => track.KeyFiles.GetValueOrDefault(pair.Key) != pair.Value)) return null;
            return () =>
            {
                track.FolderName = undo ? beforeFolder : afterFolder;
                track.KeyFiles.Clear();
                foreach (var pair in undo ? before : after) track.KeyFiles.Add(pair.Key, pair.Value);
            };
        }, track);

    private void RecordMappingHistory(InstrumentalTrack track, string beforeFolder, IReadOnlyDictionary<string, string> before)
    {
        history.Record(new([MappingHistoryChange(track, beforeFolder, before, track.FolderName,
            new Dictionary<string, string>(track.KeyFiles, StringComparer.Ordinal))]));
    }

    private void CheckInstrumentalSampleReferences(InstrumentalSampleInUseRequestMessage request)
    {
        if (ActiveInstrument(request.Context) is not { } current || Project is not { } project) return;

        bool Matches(string? file) => string.Equals(file?.Replace('\\', '/'), request.FileName, StringComparison.OrdinalIgnoreCase);
        request.Reply(Matches(project.NormalHitNormalPath) || Matches(project.SoftHitNormalPath) || Matches(project.DrumHitNormalPath) ||
            tracks.Any(track => Matches(track.SelectedSampleFileName) || track.Samples.Any(sample => Matches(sample.FileName)) ||
                track is InstrumentalTrack instrument && instrument.KeyFiles.Any(pair =>
                    (instrument != current || pair.Key != request.ReplacingKey) && Matches(pair.Value))));
    }
    private async Task<bool> ClearInstrumentKeyMappingsAsync(OHsClearInstrumentalKeyMappingsRequestedMessage request)
    {
        if (ActiveInstrument(request.Context) is not { } track || request.CancellationToken.IsCancellationRequested) return false;
        if (request.ExpectedRevision != instrumentRevision)
        {
            InstrumentResult(request.Context, request.RequestId, false, null, "Mappings changed. Review them and try again.");
            return false;
        }

        var before = new Dictionary<string, string>(track.KeyFiles, StringComparer.Ordinal);
        var folder = track.FolderName;
        using var transaction = CreateSampleTransaction();
        if (transaction is null)
        {
            if (before.Count == 0) return false;
            track.KeyFiles.Clear();
            RecordMappingHistory(track, folder, before);
            InstrumentResult(request.Context, request.RequestId, true, null);
            return true;
        }

        var token = request.CancellationToken;
        var empty = new Dictionary<string, string>(StringComparer.Ordinal);
        if (folder.Length > 0 && !tracks.OfType<InstrumentalTrack>().Any(other =>
            other != track && string.Equals(other.FolderName, folder, StringComparison.OrdinalIgnoreCase)))
        {
            var files = await sampleFiles!.ListAsync(request.Context.ProjectPath, token);
            foreach (var sample in files)
            {
                if (SampleFileService.IsTrackOwnedAudioPath(sample, folder) &&
                    !IsMappingSampleReferenced(sample, track, "", empty))
                    await transaction.StageFileAsync(sample, replacementPath: null, token);
            }
        }
        token.ThrowIfCancellationRequested();
        if (ActiveInstrument(request.Context) != track || request.ExpectedRevision != instrumentRevision)
        {
            InstrumentResult(request.Context, request.RequestId, false, null, "Mappings changed. Review them and try again.");
            return false;
        }
        var changes = transaction.GetChanges();
        if (!changes.HasChanges && before.Count == 0)
        {
            changes.Release();
            return false;
        }
        var entry = new ProjectHistoryEntry([MappingHistoryChange(track, folder, before, folder, empty)], Files: changes);
        return await CommitFileBackedProjectEditAsync(entry, token);
    }
    private void MapInstrumentKey(SetInstrumentalKeyMappingRequestedMessage m)
    {
        if (ActiveInstrument(m.Context) is not { } track) return;
        var file = string.IsNullOrWhiteSpace(m.FileName) ? null : m.FileName.Replace('\\', '/');
        var error = !InstrumentalKeys.TryGetIndex(m.Key, out _) ? "Choose C1–B9." : file is not null ? SamplePaths.GetRelativePathError(file) : null;
        if (error is null && m.FolderName is { } folder && (SamplePaths.GetFolderNameError(folder) is not null ||
            tracks.OfType<InstrumentalTrack>().Any(t => t != track && string.Equals(t.FolderName, folder, StringComparison.OrdinalIgnoreCase)))) error = "Choose an unreserved sample folder.";
        if (error is not null) { InstrumentResult(m.Context, m.RequestId, false, null, error); return; }
        if (file is not null) file = availableSamples.FirstOrDefault(n => string.Equals(n, file, StringComparison.OrdinalIgnoreCase)) ?? file;
        track.KeyFiles.TryGetValue(m.Key, out var old);
        var changed = old != file || m.FolderName is not null && track.FolderName != m.FolderName;
        var oldFolder = track.FolderName;
        var before = new Dictionary<string, string>(track.KeyFiles, StringComparer.Ordinal);
        if (m.FolderName is not null) track.FolderName = m.FolderName;
        if (changed)
        {
            if (file is null) track.KeyFiles.Remove(m.Key); else track.KeyFiles[m.Key] = file;
            RecordMappingHistory(track, oldFolder, before);
        }
        InstrumentResult(m.Context, m.RequestId, changed, null);
    }

    private void MapInstrumentKeys(SetInstrumentalKeyMappingsRequestedMessage m)
    {
        if (ActiveInstrument(m.Context) is not { } track) return;
        var error = SamplePaths.GetFolderNameError(m.FolderName);
        if (error is null && tracks.OfType<InstrumentalTrack>().Any(t => t != track && string.Equals(t.FolderName, m.FolderName, StringComparison.OrdinalIgnoreCase))) error = "This sample folder belongs to another track.";
        if (error is null && m.Mappings.Any(pair => !InstrumentalKeys.TryGetIndex(pair.Key, out _) || SamplePaths.GetRelativePathError(pair.Value) is not null)) error = "Choose valid keys and sample paths.";
        if (error is not null) { InstrumentResult(m.Context, m.RequestId, false, null, error); return; }
        var mappings = m.Mappings.ToDictionary(pair => pair.Key, pair => pair.Value.Replace('\\', '/'));
        var changed = track.FolderName != m.FolderName || mappings.Any(pair => !track.KeyFiles.TryGetValue(pair.Key, out var old) || old != pair.Value);
        var oldFolder = track.FolderName;
        var before = new Dictionary<string, string>(track.KeyFiles, StringComparer.Ordinal);
        track.FolderName = m.FolderName;
        foreach (var pair in mappings) track.KeyFiles[pair.Key] = pair.Value;
        if (changed) RecordMappingHistory(track, oldFolder, before);
        InstrumentResult(m.Context, m.RequestId, changed, null);
    }
}
