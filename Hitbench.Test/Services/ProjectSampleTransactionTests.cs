using Hitbench.Services.FileSystem;
using Hitbench.Services.ProjectFiles;

namespace Hitbench.Test.Services;

public class ProjectSampleTransactionTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task ReopenRecoversFileOnlyCommitByMarker(bool committed)
    {
        var folder = Directory.CreateTempSubdirectory("hitbench-sample-recovery-");
        try
        {
            var projectPath = Path.Combine(folder.FullName, "project.json");
            await File.WriteAllTextAsync(projectPath, "{}");
            var sample = Path.Combine(folder.CreateSubdirectory("Samples").FullName, "hit.wav");
            var storage = Path.Combine(ProjectSampleRecovery.Root(projectPath), Guid.NewGuid().ToString("N"));
            await File.WriteAllTextAsync(sample, "before");
            var before = await ProjectSampleRecovery.CaptureAsync("hit.wav", sample, storage, default);
            await File.WriteAllTextAsync(sample, "after");
            var after = await ProjectSampleRecovery.CaptureAsync("hit.wav", sample, storage, default);
            var digest = await ProjectSampleRecovery.DigestAsync(projectPath, default);
            await ProjectSampleRecovery.WriteRecordAsync(storage, new(digest, digest, false, committed,
                [new("hit.wav", before, after)]), default);

            await ProjectSampleRecovery.RecoverAsync(projectPath, default);
            Assert.That(await File.ReadAllTextAsync(sample), Is.EqualTo(committed ? "after" : "before"));
            Assert.That(Directory.Exists(storage), Is.False);
        }
        finally { folder.Delete(true); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PriorJsonRollsBackAndCandidateJsonFinishes(bool savedCandidate)
    {
        var folder = Directory.CreateTempSubdirectory("hitbench-sample-recovery-");
        try
        {
            var projectPath = Path.Combine(folder.FullName, "project.json");
            const string prior = "{\"WorkstationZoom\":32}";
            const string candidate = "{\"WorkstationZoom\":40}";
            await File.WriteAllTextAsync(projectPath, savedCandidate ? candidate : prior);
            var sample = Path.Combine(folder.CreateSubdirectory("Samples").FullName, "hit.wav");
            var storage = Path.Combine(ProjectSampleRecovery.Root(projectPath), Guid.NewGuid().ToString("N"));
            await File.WriteAllTextAsync(sample, "before");
            var before = await ProjectSampleRecovery.CaptureAsync("hit.wav", sample, storage, default);
            await File.WriteAllTextAsync(sample, "after");
            var after = await ProjectSampleRecovery.CaptureAsync("hit.wav", sample, storage, default);
            await ProjectSampleRecovery.WriteRecordAsync(storage, new(
                ProjectSampleRecovery.Digest(System.Text.Encoding.UTF8.GetBytes(prior)),
                ProjectSampleRecovery.Digest(System.Text.Encoding.UTF8.GetBytes(candidate)),
                false, false, [new("hit.wav", before, after)]), default);

            await ProjectSampleRecovery.RecoverAsync(projectPath, default);
            Assert.That(await File.ReadAllTextAsync(sample), Is.EqualTo(savedCandidate ? "after" : "before"));
            Assert.That(await File.ReadAllTextAsync(projectPath), Is.EqualTo(savedCandidate ? candidate : prior));
            Assert.That(Directory.Exists(storage), Is.False);
        }
        finally { folder.Delete(true); }
    }

    [Test]
    public async Task ReplayRejectsChangedBytesAtSamePath()
    {
        var folder = Directory.CreateTempSubdirectory("hitbench-sample-history-");
        try
        {
            var projectPath = Path.Combine(folder.FullName, "project.json");
            await File.WriteAllTextAsync(projectPath, "{}");
            var sample = Path.Combine(folder.CreateSubdirectory("Samples").FullName, "hit.wav");
            await File.WriteAllTextAsync(sample, "before");
            var replacement = Path.Combine(folder.FullName, "source.wav");
            await File.WriteAllTextAsync(replacement, "after");
            var transaction = new ProjectSampleTransaction(projectPath);
            await transaction.StageFileAsync("hit.wav", replacement, default);
            var changes = transaction.GetChanges();
            var projectFiles = new ProjectFileService(folder.FullName);
            Assert.That(await File.ReadAllTextAsync(sample), Is.EqualTo("before"));
            await changes.CommitAsync(projectFiles, "{}", undo: false, default);
            Assert.That(await File.ReadAllTextAsync(sample), Is.EqualTo("after"));

            await File.WriteAllTextAsync(sample, "external");
            Assert.ThrowsAsync<IOException>(() => changes.CommitAsync(projectFiles, "{}", undo: true, default));
            Assert.That(await File.ReadAllTextAsync(sample), Is.EqualTo("external"));

            await File.WriteAllTextAsync(sample, "after");
            await changes.CommitAsync(projectFiles, "{}", undo: true, default);
            Assert.That(await File.ReadAllTextAsync(sample), Is.EqualTo("before"));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
