using GestorDocente.Domain;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GestorDocente.Application.Mcp;

public sealed record McpCourseSnapshot(AcademicWorkspace Workspace, long Revision, bool CurrentSchema);
public sealed record McpGradeChange(string StudentId, decimal? Before, decimal After);
public sealed record McpGradeProposal(Guid Id, string CourseId, int Cut, string TargetId, long Revision,
    DateTimeOffset ExpiresAt, IReadOnlyList<McpGradeChange> Rows, string? SnapshotHash = null, string? Fingerprint = null);

public sealed record McpGradeReceipt(Guid Id, string CourseId, int Cut, string TargetId, long AppliedRevision,
    DateTimeOffset CreatedAt, IReadOnlyList<McpGradeChange> Changes, bool Reverted = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Fingerprint = null)
{
    public static readonly TimeSpan UndoWindow = TimeSpan.FromDays(7);
}

internal static class McpSnapshot
{
    public static string Hash(AcademicWorkspace workspace) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(workspace)));
}

public interface IMcpCatalogStore : ICatalogStore
{
    McpCourseSnapshot ReadMcpCourse(string courseId);
    McpGradeReceipt? FindMcpReceipt(Guid id);
}

public interface IMcpWorkspaceStore : IWorkspaceStore
{
    long Revision { get; }
    void SaveGradeOperation(AcademicWorkspace workspace, McpGradeReceipt receipt, bool undo);
}
