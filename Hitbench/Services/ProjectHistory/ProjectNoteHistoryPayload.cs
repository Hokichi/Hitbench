using Hitbench.Resources.DataModels;

namespace Hitbench.Services.ProjectHistory;

internal sealed record ProjectNoteHistoryPayload(int Index, InstrumentalNoteSnapshot[] Before, InstrumentalNoteSnapshot[] After);
