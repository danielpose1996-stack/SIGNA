using GestorDocente.Domain;

namespace GestorDocente.Application.Mcp;

public sealed record McpCourseSnapshot(AcademicWorkspace Workspace, long Revision, bool CurrentSchema);
public sealed record McpGradeChange(string StudentId, decimal? Before, decimal After);
public sealed record McpReviewRow(string StudentId, string StudentName, decimal? Before, decimal After);
public sealed record McpGradeProposal(Guid Id, string CourseId, int Cut, string TargetId, long Revision,
    DateTimeOffset ExpiresAt, IReadOnlyList<McpReviewRow> Rows);

public sealed record McpGradeReceipt(Guid Id, string CourseId, int Cut, string TargetId, long AppliedRevision,
    DateTimeOffset CreatedAt, IReadOnlyList<McpGradeChange> Changes, bool Reverted = false)
{
    public static readonly TimeSpan UndoWindow = TimeSpan.FromDays(7);
}

public interface IMcpWorkspaceStore : IWorkspaceStore
{
    long Revision { get; }
    void SaveGradeOperation(AcademicWorkspace workspace, McpGradeReceipt receipt, bool undo);
}
