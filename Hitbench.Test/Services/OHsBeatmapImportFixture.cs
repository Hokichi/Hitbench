using Hitbench.Services.FileSystem;

namespace Hitbench.Test.Services;

internal sealed class OHsBeatmapImportFixture : IDisposable
{
    internal string DirectoryPath { get; } = Directory.CreateTempSubdirectory("beatmap-import-").FullName;

    internal string Write(string timing, string objects, string general = "", string difficulty = "SliderMultiplier:1")
    {
        var path = Path.Combine(DirectoryPath, "test.osu");
        File.WriteAllText(path, $"osu file format v14\n[General]\n{general}\n[Difficulty]\n{difficulty}\n[TimingPoints]\n{timing}\n[HitObjects]\n{objects}");
        return path;
    }

    internal string Audio(string relativePath, byte value = 1)
    {
        var path = Path.Combine(DirectoryPath, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [value]);
        return path;
    }

    public void Dispose() => Directory.Delete(DirectoryPath, true);
}
