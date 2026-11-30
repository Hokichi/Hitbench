namespace Hitbench.Services.FileSystem;

internal sealed record ProjectSamplePathChange(string Name, ProjectSamplePathState? Before, ProjectSamplePathState? After);
