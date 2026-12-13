using Hitbench.Core.Enums;
using Hitbench.Resources.DataModels;
using Hitbench.Services.FileSystem;
using Hitbench.Services.ProjectFiles;

namespace Hitbench.Test.Services;

public sealed class OHsBeatmapImportStagerTests
{
    [Test]
    public async Task SameStemDifferentBytes()
    {
        using var fixture = new OHsBeatmapImportFixture();
        var first = fixture.Audio("first/a.wav", 1);
        var second = fixture.Audio("second/a.wav", 2);
        var map = fixture.Write("", "");
        var projectPath = Path.Combine(fixture.DirectoryPath, "project.json");
        await File.WriteAllTextAsync(projectPath, "{}");
        var existing = fixture.Audio("Samples/Mapset/a.wav", 1);
        using var transaction = new ProjectSampleTransaction(projectPath);
        var tracks = await OHsBeatmapImportStager.StageAsync(transaction, map,
            [new("first/a.wav", await ProjectSampleRecovery.DigestAsync(first, default), SampleType.Clap, "Soft", [1003]),
             new("second/a.wav", await ProjectSampleRecovery.DigestAsync(second, default), SampleType.Normal, "None", [1217])],
            [], 3000, default);
        Assert.That(tracks.Select(track => track.SelectedSampleFileName), Is.EqualTo(new[] { "Mapset/a.wav", "Mapset/a (2).wav" }));
        Assert.That(tracks.Select(track => track.Name), Is.EqualTo(new[] { "a", "a (1)" }));
        Assert.That(tracks.Select(track => track.Samples.Single().Timestamp), Is.EqualTo(new[] { 1003, 1217 }));
        Assert.That(tracks.Select(track => track.Samples.Single().FileName), Is.EqualTo(tracks.Select(track => track.SelectedSampleFileName)));
        var changes = transaction.GetChanges();
        try
        {
            var files = new ProjectFileService(fixture.DirectoryPath);
            await changes.CommitAsync(files, "{}", undo: false, default);
            Assert.That(await File.ReadAllBytesAsync(Path.Combine(Path.GetDirectoryName(existing)!, "a (2).wav")), Is.EqualTo(new byte[] { 2 }));
            await changes.CommitAsync(files, "{}", undo: true, default);
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(existing)!), Is.EqualTo(new[] { Path.GetFullPath(existing) }));
            Assert.That(await File.ReadAllBytesAsync(existing), Is.EqualTo(new byte[] { 1 }));
        }
        finally { changes.Release(); }
    }

    [TestCase("changed", 1003)]
    [TestCase("missing", 1003)]
    [TestCase("valid", -1)]
    [TestCase("valid", 3000)]
    public async Task ChangedSourceOrOutOfRange(string condition, int timestamp)
    {
        using var fixture = new OHsBeatmapImportFixture();
        var audio = fixture.Audio("a.wav");
        var map = fixture.Write("", "");
        var proposal = new OHsBeatmapImportTrack("a.wav", await ProjectSampleRecovery.DigestAsync(audio, default),
            SampleType.Normal, "None", [timestamp]);
        if (condition == "changed") fixture.Audio("a.wav", 2);
        if (condition == "missing") File.Delete(audio);
        var project = Path.Combine(fixture.DirectoryPath, "project.json");
        await File.WriteAllTextAsync(project, "{}");
        using (var transaction = new ProjectSampleTransaction(project))
            Assert.ThrowsAsync<InvalidDataException>(async () => await OHsBeatmapImportStager.StageAsync(transaction, map, [proposal], [], 3000, default));
        Assert.That(Directory.Exists(Path.Combine(fixture.DirectoryPath, "Samples")), Is.False);
        Assert.That(await File.ReadAllTextAsync(project), Is.EqualTo("{}"));
    }
}
