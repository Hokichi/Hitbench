using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Services.FileSystem;
using Hitbench.Services.ProjectFiles;

namespace Hitbench.Test.Services;

public class OHsHitNormalSamplesTests
{
    [Test]
    public void LegacyProjectDefaultsAllHitNormalPaths()
    {
        var config = OHsHitNormalConfiguration.FromProject(ProjectDataSerializer.Deserialize("{}"));
        Assert.That(config, Is.EqualTo(new OHsHitNormalConfiguration()));
        var project = new ProjectData();
        new OHsHitNormalConfiguration("a.wav", "Mapset/b.ogg", "c.mp3").ApplyTo(project);
        Assert.That(OHsHitNormalConfiguration.FromProject(ProjectDataSerializer.Deserialize(ProjectDataSerializer.Serialize(project))),
            Is.EqualTo(new OHsHitNormalConfiguration("a.wav", "Mapset/b.ogg", "c.mp3")));
    }

    [TestCase("null")]
    [TestCase("12")]
    [TestCase("\"../bad.wav\"")]
    [TestCase("\"bad.txt\"")]
    public void MalformedHitNormalMembersAreRejected(string value) =>
        Assert.Throws<InvalidDataException>(() => ProjectDataSerializer.Deserialize("{\"NormalHitNormalPath\":" + value + "}"));

    [Test]
    public void DuplicateHitNormalMembersAreRejected() => Assert.Throws<InvalidDataException>(() =>
        ProjectDataSerializer.Deserialize("{\"NormalHitNormalPath\":\"\",\"normalhitnormalpath\":\"\"}"));

    [Test]
    public async Task ChoicesKeepSkinProjectAndMapsetSourcesDistinct()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var project = Path.Combine(root.FullName, "project", "project.json");
            var samples = Directory.CreateDirectory(Path.Combine(root.FullName, "project", "Samples"));
            var mapset = root.CreateSubdirectory("mapset");
            await File.WriteAllTextAsync(Path.Combine(samples.FullName, "normal-hitnormal.wav"), "project");
            await File.WriteAllTextAsync(Path.Combine(mapset.FullName, "normal-hitnormal.wav"), "mapset");
            var imported = samples.CreateSubdirectory("Mapset");
            await File.WriteAllTextAsync(Path.Combine(imported.FullName, "normal-hitnormal.wav"), "imported");
            await File.WriteAllTextAsync(Path.Combine(imported.FullName, "custom.ogg"), "imported");
            await File.WriteAllTextAsync(Path.Combine(imported.CreateSubdirectory("Nested").FullName, "soft-hitnormal.wav"), "nested");
            await File.WriteAllTextAsync(Path.Combine(samples.CreateSubdirectory("Piano").FullName, "C4.wav"), "nested");
            var skin = samples.CreateSubdirectory("SkinDefault");
            await File.WriteAllTextAsync(Path.Combine(skin.FullName, "normal-hitnormal.wav"), "skin");
            var service = new OHsHitNormalSamples(new SampleFileService(root.FullName));
            var (choices, hasMapsetFolder) = await service.ListAsync(project, default);
            Assert.That(hasMapsetFolder, Is.True);
            Assert.That(choices[0], Is.EqualTo(new OHsHitNormalChoice("", "Default")));
            Assert.That(choices.Skip(1).Select(choice => (choice.Path, choice.Source)), Is.EquivalentTo(new[]
            {
                ("SkinDefault/normal-hitnormal.wav", OHsHitNormalSampleSource.Skin),
                ("normal-hitnormal.wav", OHsHitNormalSampleSource.Project),
                ("Mapset/normal-hitnormal.wav", OHsHitNormalSampleSource.Mapset),
                ("Mapset/custom.ogg", OHsHitNormalSampleSource.Mapset)
            }));
            Assert.Throws<ArgumentException>(() => OHsHitNormalSamples.Resolve(project, mapset.FullName, Path.Combine(root.FullName, "outside.wav")));
            Assert.Throws<ArgumentException>(() => OHsHitNormalSamples.Resolve(project, mapset.FullName, "../escape.wav"));
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            Assert.ThrowsAsync<OperationCanceledException>(async () => await service.ListAsync(project, cancellation.Token));

        }
        finally { root.Delete(true); }
    }

    [Test]
    public async Task MapsetFolderPresenceMatchesMissingAndEmptyFolders()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var project = Path.Combine(root.CreateSubdirectory("project").FullName, "project.json");
            var original = root.CreateSubdirectory("beatmap");
            await File.WriteAllTextAsync(Path.Combine(original.FullName, "normal-hitnormal.wav"), "original");
            var service = new OHsHitNormalSamples(new SampleFileService(root.FullName));

            var (missingChoices, missingFlag) = await service.ListAsync(project, default);
            Assert.That(missingFlag, Is.False);
            Assert.That(missingChoices.Any(c => c.Source == OHsHitNormalSampleSource.Mapset), Is.False);

            Directory.CreateDirectory(Path.Combine(SamplePaths.Root(project), "Mapset"));
            var (emptyChoices, emptyFlag) = await service.ListAsync(project, default);
            Assert.That(emptyFlag, Is.True);
            Assert.That(emptyChoices.Any(c => c.Source == OHsHitNormalSampleSource.Mapset), Is.False);
        }
        finally { root.Delete(true); }
    }

    [Test]
    public void ExplicitSkinChoiceRoundTripsAndResolvesInsideSamples()
    {
        var project = new ProjectData { NormalHitNormalPath = "SkinDefault/soft-hitclap.wav" };
        var copy = ProjectDataSerializer.Deserialize(ProjectDataSerializer.Serialize(project));
        Assert.That(copy.NormalHitNormalPath, Is.EqualTo(project.NormalHitNormalPath));
        var path = Path.Combine(Path.GetTempPath(), "hitnormal-project", "project.json");
        Assert.That(OHsHitNormalSamples.Resolve(path, "", copy.NormalHitNormalPath),
            Is.EqualTo(Path.Combine(Path.GetDirectoryName(path)!, "Samples", "SkinDefault", "soft-hitclap.wav")));
    }

    [TestCase("SkinDefault/../escape.wav")]
    [TestCase("SkinDefault/nested/normal-hitnormal.wav")]
    [TestCase("SkinDefault/random.wav")]
    [TestCase("SkinDefault/normal-hitnormal.txt")]
    public void InvalidSkinPathsAreRejected(string path) =>
        Assert.That(OHsHitNormalSamples.GetPathError(path), Is.Not.Null);

    [TestCase(false)]
    [TestCase(true)]
    public void LinkedSkinFoldersAndFilesCannotResolve(bool fileLink)
    {
        var root = Directory.CreateTempSubdirectory();
        var outside = Directory.CreateTempSubdirectory();
        string? link = null;
        try
        {
            var samples = root.CreateSubdirectory("Samples");
            var target = Path.Combine(outside.FullName, "normal-hitnormal.wav");
            File.WriteAllText(target, "outside");
            if (fileLink)
            {
                var skin = samples.CreateSubdirectory("SkinDefault");
                link = Path.Combine(skin.FullName, "normal-hitnormal.wav");
                File.CreateSymbolicLink(link, target);
            }
            else
            {
                link = Path.Combine(samples.FullName, "SkinDefault");
                Directory.CreateSymbolicLink(link, outside.FullName);
            }
            Assert.Throws<ArgumentException>(() => OHsHitNormalSamples.Resolve(Path.Combine(root.FullName, "project.json"), "", "SkinDefault/normal-hitnormal.wav"));
        }
        finally
        {
            if (link is not null) { if (fileLink) File.Delete(link); else Directory.Delete(link); }
            root.Delete(true); outside.Delete(true);
        }
    }
}