using GestorDocente.Application;
using GestorDocente.Application.Mcp;
using GestorDocente.Domain;
using Xunit;

namespace GestorDocente.Application.Tests;

public class McpGradeWorkflowTests
{
    [Fact]
    public async Task Only_desktop_approval_writes_and_reversal_recovers_absent_grade()
    {
        var store = new RevisionStore();
        var service = new WorkspaceService(store);
        var original = new AcademicCutReadIndex(service.Cut(1)).Grade("s3", "t1");
        var command = new McpGradeProposal(Guid.NewGuid(), "course", 1, "t1", 4, DateTimeOffset.UtcNow.AddMinutes(1),
            [new("s2", "Ana ficticia", null, 0), new("s3", "Leo ficticio", original, 4.25m)]);

        Assert.Empty(store.Receipts);
        await service.ApplyMcpGradesAsync(command);
        var receipt = Assert.Single(store.Receipts);
        Assert.Equal(5, service.McpRevision);
        Assert.Equal(0, new AcademicCutReadIndex(service.Cut(1)).Grade("s2", "t1"));
        Assert.Equal(4.25m, new AcademicCutReadIndex(service.Cut(1)).Grade("s3", "t1"));
        await Assert.ThrowsAsync<AcademicValidationException>(() => service.ApplyMcpGradesAsync(command));

        await service.RevertMcpGradesAsync(receipt, DateTimeOffset.UtcNow);
        Assert.Null(new AcademicCutReadIndex(service.Cut(1)).Grade("s2", "t1"));
        Assert.Equal(original, new AcademicCutReadIndex(service.Cut(1)).Grade("s3", "t1"));
        Assert.Equal(6, service.McpRevision);
    }

    [Fact]
    public async Task A_post_commit_refresh_failure_preserves_the_receipt_and_prevents_replay()
    {
        var store = new RevisionStore();
        var service = new WorkspaceService(store);
        service.ChangedDetailed += _ => throw new IOException("Fallo ficticio de refresco.");
        var command = new McpGradeProposal(Guid.NewGuid(), "course", 1, "t1", 4, DateTimeOffset.UtcNow.AddMinutes(1),
            [new("s2", "Ana ficticia", null, 4)]);

        await Assert.ThrowsAsync<AcademicRefreshException>(() => service.ApplyMcpGradesAsync(command));
        Assert.Equal(command.Id, Assert.Single(store.Receipts).Id);
        Assert.Equal(4m, new AcademicCutReadIndex(service.Cut(1)).Grade("s2", "t1"));
        await Assert.ThrowsAsync<AcademicValidationException>(() => service.ApplyMcpGradesAsync(command));
        Assert.Single(store.Receipts);
    }

    [Fact]
    public async Task Closed_cuts_stale_values_invalid_targets_and_failed_storage_do_not_write()
    {
        var store = new RevisionStore();
        var service = new WorkspaceService(store);
        var command = new McpGradeProposal(Guid.NewGuid(), "course", 1, "t1", 4, DateTimeOffset.UtcNow.AddMinutes(1),
            [new("s2", "Ana ficticia", null, 3)]);
        service.Cut(1).IsLocked = true;
        await Assert.ThrowsAsync<AcademicValidationException>(() => service.ApplyMcpGradesAsync(command));
        service.Cut(1).IsLocked = false;
        await Assert.ThrowsAsync<AcademicValidationException>(() => service.ApplyMcpGradesAsync(command with { TargetId = "t" }));
        await Assert.ThrowsAsync<AcademicValidationException>(() => service.ApplyMcpGradesAsync(command with { Revision = 3 }));
        await Assert.ThrowsAsync<AcademicValidationException>(() => service.ApplyMcpGradesAsync(command with { ExpiresAt = DateTimeOffset.UnixEpoch }));
        store.Fail = true;
        await Assert.ThrowsAsync<IOException>(() => service.ApplyMcpGradesAsync(command));
        Assert.Empty(store.Receipts);
        Assert.Equal(4, service.McpRevision);
        Assert.Null(new AcademicCutReadIndex(service.Cut(1)).Grade("s2", "t1"));
    }

    private sealed class RevisionStore : IMcpWorkspaceStore
    {
        public long Revision { get; private set; } = 4;
        public bool Fail { get; set; }
        public List<McpGradeReceipt> Receipts { get; } = [];
        public AcademicWorkspace Load()
        {
            var workspace = DemoWorkspaceFactory.Create();
            workspace.IsDemo = false;
            workspace.CourseId = "course";
            workspace.Cuts[0].Grades.RemoveAll(g => g.StudentId == "s2" && g.ActivityId == "t1");
            return workspace;
        }
        public void Save(AcademicWorkspace workspace) => Revision++;
        public void SaveGradeOperation(AcademicWorkspace workspace, McpGradeReceipt receipt, bool undo)
        {
            if (Fail) throw new IOException("Fallo ficticio.");
            if (!undo) Receipts.Add(receipt);
            Revision++;
        }
    }
}
