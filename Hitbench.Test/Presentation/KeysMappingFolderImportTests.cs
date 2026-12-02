using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Services;
using Hitbench.Services.FileSystem;
using Hitbench.Services.ProjectFiles;
using Hitbench.ViewModels.Popups;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public sealed class KeysMappingFolderImportTests
{
    [Test]
    public async Task ClosingAfterFirstCommittedCopyDoesNotStartSecondCopy()
    {
        var track = new InstrumentalTrack { Name = "Piano" };
        var entered = new TaskCompletionSource();
        var commit = new TaskCompletionSource<string>();
        var calls = 0;
        var files = new StubSampleFileService([]) { Import = (_, _, _) => { calls++; entered.TrySetResult(); return commit.Task; } };
        await RunOwnerAsync(track, files, async vm =>
        {
            var importing = vm.OpenFolderAsync(default);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var closing = vm.DeactivateAsync();
            commit.SetResult("Piano/committed.wav");
            await Task.WhenAll(importing, closing);
            Assert.That(track.KeyFiles.Values, Does.Contain("Piano/committed.wav"));
            Assert.That(track.FolderName, Is.EqualTo("Piano"));
            Assert.That(calls, Is.EqualTo(1));
        }, new(source), new());
    }

    [Test]
    public async Task CancellationAfterReturnedCopyPublishesThatKeyAndFolder()
    {
        var track = new InstrumentalTrack { Name = "Piano" };
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        string? committed = null;
        var files = new StubSampleFileService([])
        {
            Import = (_, path, _) =>
        {
            calls++;
            committed = "Piano/" + Path.GetFileName(path);
            cancellation.Cancel();
            return Task.FromResult(committed);
        }
        };
        await RunOwnerAsync(track, files, async vm =>
        {
            await vm.OpenFolderAsync(cancellation.Token);
            Assert.That(track.KeyFiles.Values, Does.Contain(committed));
            Assert.That(track.FolderName, Is.EqualTo("Piano"));
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(vm.IsBusy, Is.False);
        }, new(source), new());
    }

    private string root = null!, source = null!, project = null!;

    [SetUp]
    public void Setup()
    {
        root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        source = Directory.CreateDirectory(Path.Combine(root, "Source")).FullName;
        project = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "Project")).FullName, "project.json");
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(project)!, "Samples"));
        File.WriteAllText(project, "{}");
        File.WriteAllBytes(Path.Combine(source, "C3.wav"), [3]); File.WriteAllBytes(Path.Combine(source, "c#4.ogg"), [4]);
        File.WriteAllBytes(Path.Combine(source, "unknown.wav"), [5]);
    }

    [TearDown] public void Cleanup() => Directory.Delete(root, true);

    [TestCase(false, false, false)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(true, true, false)]
    [TestCase(true, true, true)]
    public async Task IncomingFilenameIsAvailableAfterImport(bool transactional, bool folderImport, bool missing)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(project)!, "Samples", "Piano"));
        var old = Path.Combine(folder.FullName, "E4.wav");
        var incoming = Path.Combine(source, "E4H.wav");
        if (!missing) File.WriteAllBytes(old, [1]);
        File.WriteAllBytes(incoming, [7]);
        var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano",
            KeyFiles = new() { ["E4"] = missing ? "Piano/E4H.wav" : "Piano/E4.wav" }, Notes = [new() { Key = "E4", Timestamp = 100 }] };
        var chooser = new StubMappingConflictDialogService
        {
            Select = (rows, _) =>
            {
                var popup = new MappingConflictsPopupVM(rows);
                popup.SelectAllIncomingCommand.Execute(null);
                return Task.FromResult<IReadOnlyDictionary<string, string>?>(popup.Confirm());
            }
        };
        var audio = new StubWorkstationAudioService();
        await RunOwnerAsync(track, new SampleFileService(), async vm =>
        {
            if (folderImport) await vm.OpenFolderAsync(default);
            else await vm.OpenKeyAsync("E4", default);
            var row = vm.Rows.Single(row => row.Key == "E4");
            Assert.That(row.FileName, Is.EqualTo("Piano/E4H.wav"));
            Assert.That(row.IsMissing, Is.False);
        }, new(folderImport ? source : incoming), chooser, projectFiles: transactional ? new ProjectFileService(root) : null,
        afterClose: async owner =>
        {
            await owner.FlushPlaybackUpdatesAsync();
            Assert.That(audio.SampleUpdates.Last().Select(sample => sample.FileName), Does.Contain("Piano/E4H.wav"));
        }, audio: audio);
        Assert.That(File.ReadAllBytes(Path.Combine(folder.FullName, "E4H.wav")), Is.EqualTo(new byte[] { 7 }));
        Assert.That(File.ReadAllBytes(incoming), Is.EqualTo(new byte[] { 7 }));
        Assert.That(File.Exists(old), Is.False);
        if (transactional)
            Assert.That(ProjectDataSerializer.Deserialize(File.ReadAllText(project)).Tracks.OfType<InstrumentalTrack>().Single().KeyFiles["E4"], Is.EqualTo("Piano/E4H.wav"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task IdenticalOccupiedFilenameIsReusedWithoutRewrite(bool transactional)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(project)!, "Samples", "Piano"));
        var existing = Path.Combine(folder.FullName, "C3.wav");
        File.WriteAllBytes(existing, [3]);
        File.SetLastWriteTimeUtc(existing, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var modified = File.GetLastWriteTimeUtc(existing);
        var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano", KeyFiles = new() { ["C3"] = "Piano/C3-old.wav" } };
        var other = new Track { SelectedSampleFileName = "Piano/C3.wav" };
        await RunOwnerAsync(track, new SampleFileService(), vm => vm.OpenFolderAsync(default), new(source),
            SelectIncoming(Path.Combine(source, "C3.wav")), other, transactional ? new ProjectFileService(root) : null);
        Assert.That(track.KeyFiles["C3"], Is.EqualTo("Piano/C3.wav"));
        Assert.That(File.GetLastWriteTimeUtc(existing), Is.EqualTo(modified));
        Assert.That(folder.GetFiles("*.wav").Select(file => file.Name), Is.EqualTo(new[] { "C3.wav" }));
    }

    [TestCase(false, "Piano C3.wav", "Piano C3.wav")]
    [TestCase(true, "Piano C3.wav", "Piano C3.wav")]
    [TestCase(false, "C3.wav", "C3 (2).wav")]
    [TestCase(true, "C3.wav", "C3 (2).wav")]
    public async Task FolderConflictPreservesExactNameAndProtectsOccupiedFiles(bool transactional, string incomingName, string savedName)
    {
        var trackFolder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(project)!, "Samples", "Piano"));
        var destination = Path.Combine(trackFolder.FullName, savedName);
        var savedPath = "Piano/" + savedName;
        var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano", KeyFiles = new() { ["C3"] = savedPath } };
        File.WriteAllBytes(destination, [1]);
        var incoming = Path.Combine(source, incomingName);
        File.WriteAllBytes(incoming, [3]);
        var occupied = Path.Combine(trackFolder.FullName, "C3.wav");
        if (incomingName != savedName) File.WriteAllBytes(occupied, [7]);
        var chooser = SelectIncoming(incoming);

        await RunOwnerAsync(track, new SampleFileService(), vm => vm.OpenFolderAsync(default), new(source), chooser,
            projectFiles: transactional ? new ProjectFileService(root) : null);

        Assert.That(track.KeyFiles["C3"], Is.EqualTo(savedPath));
        Assert.That(File.ReadAllBytes(destination), Is.EqualTo(new byte[] { incomingName == savedName ? (byte)3 : (byte)1 }));
        if (incomingName != savedName)
            Assert.That(File.ReadAllBytes(occupied), Is.EqualTo(new byte[] { 7 }));
        Assert.That(trackFolder.GetFiles("*.wav"), Has.Length.EqualTo(incomingName == savedName ? 1 : 2));
        if (transactional)
        {
            var saved = ProjectDataSerializer.Deserialize(File.ReadAllText(project));
            Assert.That(((InstrumentalTrack)saved.Tracks.Single()).KeyFiles["C3"], Is.EqualTo(savedPath));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReplacingNumberedMappingSupportsReplayAndFailedSave(bool failSave)
    {
        const string path = "Piano/C3 (2).wav";
        var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano", KeyFiles = new() { ["C3"] = path } };
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(project)!, "Samples", "Piano"));
        var destination = Path.Combine(folder.FullName, "C3 (2).wav");
        File.WriteAllBytes(destination, [1]);
        var named = Path.Combine(folder.FullName, "C3.wav");
        var incoming = Path.Combine(source, "C3.wav");
        var projects = new StubProjectFileService((_, _, _) => Task.FromResult(project))
        {
            Save = (file, json, token) => failSave && File.Exists(named)
                ? Task.FromException(new IOException("save failed"))
                : File.WriteAllTextAsync(file, json, token)
        };

        await RunOwnerAsync(track, new SampleFileService(), async vm =>
        {
            await vm.OpenFolderAsync(default);
            if (failSave) Assert.That(vm.ErrorMessage, Does.Contain("save failed"));
        }, new(source), SelectIncoming(incoming), projectFiles: projects, afterClose: async owner =>
        {
            Assert.That(track.KeyFiles["C3"], Is.EqualTo(failSave ? path : "Piano/C3.wav"));
            Assert.That(File.Exists(destination), Is.EqualTo(failSave));
            Assert.That(File.Exists(named), Is.EqualTo(!failSave));
            if (failSave)
            {
                Assert.That(owner.UndoCommand.CanExecute(null), Is.False);
                return;
            }
            await owner.UndoCommand.ExecuteAsync(null);
            Assert.That(track.KeyFiles["C3"], Is.EqualTo(path));
            Assert.That(File.ReadAllBytes(destination), Is.EqualTo(new byte[] { 1 }));
            await owner.RedoCommand.ExecuteAsync(null);
            Assert.That(track.KeyFiles["C3"], Is.EqualTo("Piano/C3.wav"));
            Assert.That(File.ReadAllBytes(named), Is.EqualTo(new byte[] { 3 }));
            Assert.That(File.Exists(destination), Is.False);
        });
    }

    private static StubMappingConflictDialogService SelectIncoming(string incoming) => new()
    {
        Select = (_, _) => Task.FromResult<IReadOnlyDictionary<string, string>?>(new Dictionary<string, string> { ["C3"] = incoming })
    };

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReplacementDoesNotOverwriteAnotherIncomingKeySource(bool transactional)
    {
        var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano", KeyFiles = new() { ["C3"] = "Piano/D3.wav" } };
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(project)!, "Samples", "Piano"));
        var c3 = Path.Combine(folder.FullName, "C3.wav");
        var d3 = Path.Combine(folder.FullName, "D3.wav");
        File.WriteAllBytes(c3, [3]);
        File.WriteAllBytes(d3, [4]);

        await RunOwnerAsync(track, new SampleFileService(), vm => vm.OpenFolderAsync(default), new(folder.FullName),
            SelectIncoming(c3), projectFiles: transactional ? new ProjectFileService(root) : null);

        Assert.That(track.KeyFiles["C3"], Is.EqualTo("Piano/C3.wav"));
        Assert.That(track.KeyFiles["D3"], Is.EqualTo("Piano/D3.wav"));
        Assert.That(File.ReadAllBytes(d3), Is.EqualTo(new byte[] { 4 }));
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task SharedSavedPathKeepsOtherReferenceAndBytes(bool transactional, bool sameTrack)
    {
        const string path = "Piano/C3.wav";
        var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano", KeyFiles = new() { ["C3"] = path } };
        var otherTrack = sameTrack ? null : new Track { SelectedSampleFileName = path };
        if (sameTrack) track.KeyFiles["D3"] = path;
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(project)!, "Samples", "Piano"));
        var destination = Path.Combine(folder.FullName, "C3.wav");
        File.WriteAllBytes(destination, [1]);
        await RunOwnerAsync(track, new SampleFileService(), vm => vm.OpenFolderAsync(default), new(source),
            SelectIncoming(Path.Combine(source, "C3.wav")), otherTrack, transactional ? new ProjectFileService(root) : null);
        Assert.That(track.KeyFiles["C3"], Is.EqualTo(path));
        Assert.That(sameTrack ? track.KeyFiles["D3"] : otherTrack!.SelectedSampleFileName, Is.EqualTo(path));
        Assert.That(File.ReadAllBytes(destination), Is.EqualTo(new byte[] { 1 }));
        Assert.That(File.Exists(Path.Combine(folder.FullName, "C3 (2).wav")), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FolderConflictWithDifferentFormatKeepsIncomingExtension(bool transactional)
    {
        var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano", KeyFiles = new() { ["C3"] = "Piano/C3.ogg" } };
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(project)!, "Samples", "Piano"));
        var old = Path.Combine(folder.FullName, "C3.ogg");
        File.WriteAllBytes(old, [1]);
        await RunOwnerAsync(track, new SampleFileService(), vm => vm.OpenFolderAsync(default), new(source),
            SelectIncoming(Path.Combine(source, "C3.wav")), projectFiles: transactional ? new ProjectFileService(root) : null);
        Assert.That(track.KeyFiles["C3"], Is.EqualTo("Piano/C3.wav"));
        Assert.That(File.ReadAllBytes(Path.Combine(folder.FullName, "C3.wav")), Is.EqualTo(new byte[] { 3 }));
        Assert.That(File.Exists(old), Is.False);
    }

    [TestCase(false, false, ".ogg")]
    [TestCase(false, true, ".ogg")]
    [TestCase(true, false, ".ogg")]
    [TestCase(true, true, ".ogg")]
    [TestCase(false, true, ".wav")]
    [TestCase(true, false, ".wav")]
    public async Task ReplacingAKeySampleRemovesItsOldCopyOnlyWhenUnreferenced(bool folderImport, bool shared, string oldExtension)
    {
        var previous = "Piano/C3" + oldExtension;
        var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano", KeyFiles = new() { ["C3"] = previous } };
        var otherTrack = shared ? new Track { SelectedSampleFileName = previous } : null;
        var trackFolder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(project)!, "Samples", "Piano")).FullName;
        var oldPath = Path.Combine(trackFolder, "C3" + oldExtension);
        File.WriteAllBytes(oldPath, [1]);
        var incoming = Path.Combine(source, "C3.wav");
        var chooser = new StubMappingConflictDialogService
        {
            Select = (_, _) => Task.FromResult<IReadOnlyDictionary<string, string>?>(new Dictionary<string, string> { ["C3"] = incoming })
        };

        await RunOwnerAsync(track, new SampleFileService(), async vm =>
        {
            if (folderImport) await vm.OpenFolderAsync(default);
            else await vm.OpenKeyAsync("C3", default);

            const string replacement = "C3.wav";
            Assert.That(track.KeyFiles["C3"], Is.EqualTo("Piano/" + replacement));
            Assert.That(File.ReadAllBytes(Path.Combine(trackFolder, replacement)), Is.EqualTo(new byte[] { shared && oldExtension == ".wav" ? (byte)1 : (byte)3 }));
            Assert.That(File.Exists(oldPath), Is.EqualTo(shared || oldExtension == ".wav"));
            Assert.That(Directory.GetFiles(trackFolder, "C3*"), Has.Length.EqualTo(shared && oldExtension != ".wav" ? 2 : 1));
            if (shared) Assert.That(File.ReadAllBytes(oldPath), Is.EqualTo(new byte[] { 1 }));
        }, new(folderImport ? source : incoming), chooser, otherTrack);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReplacedFileStaysAvailableUntilNewMappingSaves(bool failSave)
    {
        var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano", KeyFiles = new() { ["C3"] = "Piano/C3.ogg" } };
        var trackFolder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(project)!, "Samples", "Piano")).FullName;
        var oldPath = Path.Combine(trackFolder, "C3.ogg");
        File.WriteAllBytes(oldPath, [1]);
        var saving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var projectFiles = new StubProjectFileService((_, _, _) => throw new NotSupportedException())
        {
            Save = (_, _, _) =>
            {
                if (track.KeyFiles["C3"] != "Piano/C3.wav") return Task.CompletedTask;
                saving.TrySetResult();
                return finishSave.Task;
            }
        };

        var keptOldFileWhileSaving = false;
        var waitedForSave = false;
        Task RunReplacementAsync() => RunOwnerAsync(track, new SampleFileService(), async vm =>
        {
            var replacing = vm.OpenKeyAsync("C3", default);
            try
            {
                await saving.Task.WaitAsync(TimeSpan.FromSeconds(3));
                keptOldFileWhileSaving = File.Exists(oldPath) && File.ReadAllBytes(oldPath).SequenceEqual(new byte[] { 1 });
                waitedForSave = !replacing.IsCompleted;
            }
            finally
            {
                if (failSave) finishSave.TrySetException(new IOException("disk full"));
                else finishSave.TrySetResult();
            }
            await replacing;
            Assert.That(vm.ErrorMessage, Is.EqualTo(failSave ? "disk full" : null));
            Assert.That(track.KeyFiles["C3"], Is.EqualTo(failSave ? "Piano/C3.ogg" : "Piano/C3.wav"));
        }, new(Path.Combine(source, "C3.wav")), new(), projectFiles: projectFiles);

        await RunReplacementAsync();

        Assert.That(keptOldFileWhileSaving, Is.True);
        Assert.That(waitedForSave, Is.True);
        Assert.That(File.Exists(oldPath), Is.EqualTo(failSave));
    }

    [TestCase("incoming", false)]
    [TestCase("existing", false)]
    [TestCase("cancel", false)]
    [TestCase("incoming", true)]
    [TestCase("existing", true)]
    [TestCase("cancel", true)]
    public async Task ConflictChoiceControlsCopiedFilesAndPreservesOtherKeys(string choice, bool transactional)
    {
        var track = new InstrumentalTrack { Name = "R&B", KeyFiles = new() { ["C3"] = "old.wav", ["B9"] = "unrelated.wav" } };
        var conflicts = new StubMappingConflictDialogService { Select = (rows, _) => Task.FromResult<IReadOnlyDictionary<string, string>?>(choice == "cancel" ? null : new Dictionary<string, string> { ["C3"] = choice == "existing" ? rows[0].ExistingPath! : rows[0].IncomingPaths.Single() }) };
        var files = new SampleFileService(); var picker = new StubSampleFileDialogService(source);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(project)!, "Samples", "old.wav"), [1]);
        await RunOwnerAsync(track, files, async vm =>
        {
            await vm.OpenFolderAsync(default);
            Assert.That(picker.Mode, Is.EqualTo(SampleSelectionMode.Folder));
            Assert.That(conflicts.Conflicts!.Single().Key, Is.EqualTo("C3"));
            Assert.That(track.KeyFiles["B9"], Is.EqualTo("unrelated.wav"));
            if (choice == "cancel") { Assert.That(track.FolderName, Is.Empty); Assert.That(track.KeyFiles["C3"], Is.EqualTo("old.wav")); Assert.That(Directory.Exists(Path.Combine(Path.GetDirectoryName(project)!, "Samples", "RB")), Is.False); }
            else
            {
                Assert.That(track.KeyFiles["C#4"], Is.EqualTo("RB/c#4.ogg"));
                Assert.That(track.KeyFiles["C3"], Is.EqualTo(choice == "existing" ? "old.wav" : "RB/C3.wav"));
                Assert.That(File.Exists(Path.Combine(Path.GetDirectoryName(project)!, "Samples", "RB", "C3.wav")), Is.EqualTo(choice != "existing"));
                Assert.That(vm.ImportStatus, Does.Contain("ignored"));
            }
        }, picker, conflicts, projectFiles: transactional ? new ProjectFileService(root) : null);
    }

    [Test]
    public async Task ConflictsAreLoggedBeforeModalOpens()
    {
        File.WriteAllBytes(Path.Combine(source, "C3.mp3"), [6]);
        using var output = new StringWriter();
        using var listener = new System.Diagnostics.TextWriterTraceListener(output);
        System.Diagnostics.Trace.Listeners.Add(listener);
        var conflicts = new StubMappingConflictDialogService
        {
            Select = (rows, _) =>
        {
            listener.Flush();
            Assert.That(output.ToString(), Does.Contain("C3").And.Contain("C3.mp3").And.Contain("C3.wav"));
            return Task.FromResult<IReadOnlyDictionary<string, string>?>(null);
        }
        };
        try { await RunOwnerAsync(new InstrumentalTrack { Name = "Piano" }, new SampleFileService(), vm => vm.OpenFolderAsync(default), new(source), conflicts); }
        finally { System.Diagnostics.Trace.Listeners.Remove(listener); }
    }

    [Test]
    public async Task DuplicateKeysReachChooserAndNoCandidatesAllocateNothing()
    {
        File.WriteAllBytes(Path.Combine(source, "C3.mp3"), [6]);
        var track = new InstrumentalTrack { Name = "Piano" }; var conflicts = new StubMappingConflictDialogService();
        await RunOwnerAsync(track, new SampleFileService(), async vm =>
        {
            await vm.OpenFolderAsync(default);
            Assert.That(conflicts.Conflicts!.Single().IncomingPaths, Has.Count.EqualTo(2));
            Assert.That(track.KeyFiles["C3"], Is.EqualTo("Piano/C3.mp3"));
        }, new(source), conflicts);
        foreach (var path in Directory.GetFiles(source)) File.Delete(path);
        var emptyTrack = new InstrumentalTrack { Name = "Empty" };
        await RunOwnerAsync(emptyTrack, new SampleFileService(), async vm =>
        {
            await vm.OpenFolderAsync(default); Assert.That(emptyTrack.FolderName, Is.Empty);
            Assert.That(vm.ImportStatus, Does.Contain("No matching"));
        }, new(source), new());
    }

    [Test]
    public async Task CopyFailureRetainsOldMappingButOtherKeysSucceed()
    {
        var track = new InstrumentalTrack { Name = "Piano", KeyFiles = new() { ["C3"] = "old.wav" } };
        var files = new StubSampleFileService(["old.wav"]) { Import = (_, path, _) => Path.GetFileName(path) == "C3.wav" ? Task.FromException<string>(new IOException("read failed")) : Task.FromResult("Piano/c#4.ogg") };
        await RunOwnerAsync(track, files, async vm =>
        {
            await vm.OpenFolderAsync(default);
            Assert.That(track.KeyFiles["C3"], Is.EqualTo("old.wav")); Assert.That(track.KeyFiles["C#4"], Is.EqualTo("Piano/c#4.ogg"));
            Assert.That(vm.ErrorMessage, Does.Contain("read failed"));
        }, new(source), new());
    }

    [Test]
    public async Task LateConflictCompletionAfterCloseCannotImport()
    {
        var track = new InstrumentalTrack { Name = "Piano", KeyFiles = new() { ["C3"] = "old.wav" } };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IReadOnlyDictionary<string, string>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var conflicts = new StubMappingConflictDialogService { Select = (_, _) => { entered.SetResult(); return release.Task; } };
        await RunOwnerAsync(track, new SampleFileService(), async vm =>
        {
            var importing = vm.OpenFolderAsync(default); await entered.Task;
            Assert.That(vm.CanClose, Is.False); Assert.That(vm.OpenFolderCommand.CanExecute(null), Is.False);
            var closing = vm.DeactivateAsync(); Assert.That(closing.IsCompleted, Is.False);
            release.SetResult(new Dictionary<string, string> { ["C3"] = Path.Combine(source, "C3.wav") });
            await Task.WhenAll(importing, closing);
            Assert.That(track.KeyFiles["C3"], Is.EqualTo("old.wav")); Assert.That(track.FolderName, Is.Empty);
        }, new(source), conflicts);
    }

    [Test]
    public async Task AcceptedSuccessfulKeysSurviveCancellationDuringLaterCopy()
    {
        var track = new InstrumentalTrack { Name = "Piano" };
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var files = new StubSampleFileService(["Piano/c#4.ogg"])
        {
            Import = async (_, path, token) =>
        {
            if (Path.GetFileName(path) == "C3.wav") { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); }
            return "Piano/" + Path.GetFileName(path);
        }
        };
        await RunOwnerAsync(track, files, async vm =>
        {
            var importing = vm.OpenFolderAsync(cancellation.Token); await entered.Task;
            cancellation.Cancel(); await importing;
            Assert.That(track.KeyFiles["C#4"], Is.EqualTo("Piano/c#4.ogg"));
            Assert.That(track.KeyFiles.ContainsKey("C3"), Is.False);
            Assert.That(vm.ImportStatus, Does.Contain("interrupted")); Assert.That(vm.IsBusy, Is.False);
        }, new(source), new());
    }

    [Test]
    public async Task ClosingQueuedManualEditsFlushesDirtyDrafts()
    {
        var track = new InstrumentalTrack { Name = "Piano" };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var files = new StubSampleFileService(["new.wav"])
        {
            Import = async (_, _, token) =>
        { if (Interlocked.Increment(ref calls) == 1) { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); } return "Piano/new.wav"; }
        };
        await RunOwnerAsync(track, files, async vm =>
        {
            vm.Rows.Single(r => r.Key == "C3").DraftFileName = "new.wav";
            vm.Rows.Single(r => r.Key == "D3").DraftFileName = "new.wav";
            var first = vm.CommitMappingAsync("C3", "new.wav"); await entered.Task;
            var second = vm.CommitMappingAsync("D3", "new.wav");
            var closing = vm.DeactivateAsync();
            await first;
            try { await second; } catch (OperationCanceledException) { }
            await closing;
            Assert.That(track.KeyFiles["C3"], Is.EqualTo("Piano/new.wav")); Assert.That(track.KeyFiles["D3"], Is.EqualTo("Piano/new.wav"));
        }, new(source), new());
    }

    [Test]
    public async Task MissingManualMappingStaysMissingWhenFolderRefreshFails()
    {
        var track = new InstrumentalTrack { Name = "Piano" };
        var files = new StubSampleFileService([]);
        await RunOwnerAsync(track, files, async vm =>
        {
            files.List = (_, _) => Task.FromException<IReadOnlyList<string>>(new IOException("scan failed"));
            Assert.That(await vm.CommitMappingAsync("C3", "missing.wav"), Is.True);
            Assert.That(track.KeyFiles["C3"], Is.EqualTo("Piano/missing.wav"));
            Assert.That(vm.Rows.Single(row => row.Key == "C3").IsMissing, Is.True);
        }, new(source), new());
    }

    private async Task RunOwnerAsync(InstrumentalTrack track, ISampleFileService files, Func<KeysMappingDrawerVM, Task> work, StubSampleFileDialogService picker, StubMappingConflictDialogService conflicts, Track? otherTrack = null, IProjectFileService? projectFiles = null, Func<WorkstationPageVM, Task>? afterClose = null, StubWorkstationAudioService? audio = null)
    {
        var messenger = new WeakReferenceMessenger(); var dialogs = new StubInstrumentalTrackDialogService();
        var owner = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = otherTrack is null ? [track] : [track, otherTrack], UninheritedPoints = TimingTestData.Points([0], [120]) })) },
            new MarkerPlaybackCoordinator(audio ?? new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), sampleFiles: files, messenger: messenger, instrumentDialogs: dialogs, projectFiles: projectFiles);
        dialogs.Mapping = async (snapshot, _) =>
        {
            var vm = new KeysMappingDrawerVM(snapshot, messenger, new ImmediateUiScheduler(), files, picker, conflicts);
            try { await work(vm); } finally { await vm.DeactivateAsync(); }
        };
        try
        {
            await owner.LoadAsync(project, default);
            owner.AcknowledgePresentationReady(owner.LoadGeneration);
            await owner.KeysMappingCommand.ExecuteAsync(track);
            if (afterClose is not null) await afterClose(owner);
        }
        finally { await owner.DeactivateAsync(); }
    }
}