namespace Hitbench.Services.FileSystem;

internal sealed record ProjectSampleCommitRecord(string PriorJsonDigest, string CandidateJsonDigest,
    bool Undo, bool Committed, ProjectSamplePathChange[] Paths);
