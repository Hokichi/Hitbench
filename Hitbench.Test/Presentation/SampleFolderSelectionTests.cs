using Hitbench.Resources.DataModels;
using Hitbench.Services;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Test.Presentation;

public sealed class SampleFolderSelectionTests
{
    [TestCase(OHsFolderSelectionPurpose.OsuInstallation)]
    [TestCase(OHsFolderSelectionPurpose.Mapsets)]
    public async Task MissingHomeInitialDirectoryOpensExistingParent(OHsFolderSelectionPurpose purpose)
    {
        var root = Directory.CreateTempSubdirectory("home-picker-");
        using var browser = new Hitbench.Services.FileSystem.SampleBrowserService(applicationDirectory: root.FullName);
        var vm = new SampleLoaderPopupVM(browser, new StubSamplePreviewService(), new ImmediateUiScheduler(), new PlaybackVolumeSettings());
        try
        {
            var missing = Path.Combine(root.FullName, "removed", "Songs");
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "C3.wav"), []);
            await vm.InitializeAsync(new SamplePickerContext(null, missing, SampleSelectionMode.Folder, missing, purpose), default);
            Assert.That(vm.Entries.All(entry => entry.IsDirectory), Is.True);
            Assert.That(vm.CanPreview, Is.False);
            Assert.That(vm.CurrentDirectory, Is.EqualTo(root.FullName));
            Assert.That(vm.DirectoryError, Is.Null);
            Assert.That(vm.CanConfirm, Is.True);
            Assert.That(vm.Locations[0].IsAvailable, Is.False, "Missing source shortcut must not navigate to the missing folder.");
            Assert.That(Directory.Exists(missing), Is.False, "Opening a picker must not create the missing Songs folder.");
        }
        finally { await vm.DeactivateAsync(); root.Delete(true); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ConfirmsCurrentOrSelectedFolderWithoutAudio(bool selectChild)
    {
        var browser = new StubSampleBrowserService();
        var folder = new SampleBrowserEntry(Path.Combine(browser.RootPath, "Piano"), "Piano", true);
        var audio = new SampleBrowserEntry(Path.Combine(browser.RootPath, "C3.wav"), "C3.wav", false);
        browser.Entries[browser.RootPath] = [folder, audio];
        browser.Metadata = (_, _) => throw new AssertionException("Folder selection must not decode audio.");
        var preview = new StubSamplePreviewService();
        var vm = new SampleLoaderPopupVM(browser, preview, new ImmediateUiScheduler(), new PlaybackVolumeSettings());
        vm.ConfigureSelectionMode(SampleSelectionMode.Folder);
        try
        {
            await vm.InitializeAsync(browser.RootPath, default);
            Assert.That(vm.Entries, Is.EqualTo(new[] { folder }));
            await vm.SelectAsync(audio);
            if (selectChild) await vm.SelectAsync(folder);
            Assert.That(vm.CanPreview, Is.False); Assert.That(vm.CanConfirm, Is.True);
            Assert.That(await vm.ConfirmAsync(), Is.EqualTo(new[] { selectChild ? folder.FullPath : browser.RootPath }));
            Assert.That(preview.PlayedPaths, Is.Empty);
        }
        finally { await vm.DeactivateAsync(); }
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task SampleImportFolderPreviewsAudioAndReturnsItsFolder(bool selectChild, bool autoPlay)
    {
        var browser = new StubSampleBrowserService();
        var folder = new SampleBrowserEntry(Path.Combine(browser.RootPath, "Piano"), "Piano", true);
        var audio = new SampleBrowserEntry(Path.Combine(browser.RootPath, "C3.wav"), "C3.wav", false);
        browser.Entries[browser.RootPath] = [folder, audio];
        var preview = new StubSamplePreviewService();
        var vm = new SampleLoaderPopupVM(browser, preview, new ImmediateUiScheduler(), new PlaybackVolumeSettings(applicationVolume: 37))
        {
            AutoPlaySamples = autoPlay
        };
        try
        {
            await vm.InitializeAsync(new SamplePickerContext(null, browser.RootPath, SampleSelectionMode.Folder), default);
            if (selectChild) await vm.SelectAsync(folder);
            await vm.SelectAsync(audio);
            Assert.That(vm.SelectedFile, Is.SameAs(audio));
            Assert.That(vm.Metadata, Is.Not.Null);
            Assert.That(vm.Waveform, Is.Not.Null);
            Assert.That(vm.SelectedSamples, Is.Empty);
            Assert.That(preview.Playing, Is.EqualTo(autoPlay));
            if (!autoPlay) await vm.PlayPreviewCommand.ExecuteAsync(null);
            Assert.That(preview.PlayedPaths, Is.EqualTo(new[] { audio.FullPath }));
            Assert.That(preview.PlayedVolumes, Is.EqualTo(new[] { 37 }));
            await vm.SeekAsync(.25);
            Assert.That(preview.SeekPositions, Is.EqualTo(new[] { TimeSpan.FromSeconds(.25) }));
            await vm.StopPreviewCommand.ExecuteAsync(null);
            Assert.That(preview.Playing, Is.False);
            await vm.PlayPreviewCommand.ExecuteAsync(null);
            Assert.That(preview.Playing, Is.True);
            Assert.That(await vm.ConfirmAsync(), Is.EqualTo(new[] { selectChild ? folder.FullPath : browser.RootPath }));
            Assert.That(preview.Playing, Is.False);
        }
        finally { await vm.DeactivateAsync(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SelectingFolderDiscardsPendingAudioPreview(bool metadataFails)
    {
        var browser = new StubSampleBrowserService();
        var audioPath = Path.Combine(browser.RootPath, "C3.wav");
        var folder = new SampleBrowserEntry(Path.Combine(browser.RootPath, "Piano"), "Piano", true);
        var audio = new SampleBrowserEntry(audioPath, "C3.wav", false);
        browser.Entries[browser.RootPath] = [folder, audio];
        var pending = new TaskCompletionSource<SampleFileMetadata>();
        browser.Metadata = (_, _) => pending.Task;
        var preview = new StubSamplePreviewService();
        var vm = new SampleLoaderPopupVM(browser, preview, new ImmediateUiScheduler(), new PlaybackVolumeSettings());
        try
        {
            await vm.InitializeAsync(new SamplePickerContext(null, browser.RootPath, SampleSelectionMode.Folder), default);
            if (metadataFails) await vm.SelectAsync(folder);
            var selection = vm.SelectAsync(audio);
            try
            {
                Assert.That(vm.SelectedFile, Is.SameAs(audio));
                if (!metadataFails) await vm.SelectAsync(folder);
            }
            finally
            {
                if (metadataFails) pending.SetException(new IOException("Unreadable sample"));
                else pending.SetResult(new SampleFileMetadata(audioPath, "C3.wav", "WAV", 1000, TimeSpan.FromSeconds(1), 44_100, 1));
                await selection;
            }
            Assert.That(vm.Metadata, Is.Null);
            Assert.That(vm.SelectedFile, Is.SameAs(metadataFails ? audio : null));
            Assert.That(vm.CanPreview, Is.False);
            Assert.That(preview.PlayedPaths, Is.Empty);
            Assert.That(await vm.ConfirmAsync(), Is.EqualTo(new[] { folder.FullPath }));
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task ThisPcAndFailedNavigationCannotBeConfirmed()
    {
        var browser = new StubSampleBrowserService(); browser.Entries[browser.RootPath] = [];
        var vm = new SampleLoaderPopupVM(browser, new StubSamplePreviewService(), new ImmediateUiScheduler(), new PlaybackVolumeSettings());
        vm.ConfigureSelectionMode(SampleSelectionMode.Folder);
        try
        {
            await vm.InitializeAsync(browser.RootPath, default);
            await vm.NavigateCommand.ExecuteAsync(null); Assert.That(vm.CanConfirm, Is.False);
            Assert.That(await vm.ConfirmAsync(), Is.Empty);
            await vm.NavigateCommand.ExecuteAsync(Path.Combine(browser.RootPath, "missing"));
            Assert.That(vm.CanConfirm, Is.False);
        }
        finally { await vm.DeactivateAsync(); }
    }
}
