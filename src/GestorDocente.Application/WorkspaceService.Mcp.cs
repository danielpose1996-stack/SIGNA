using GestorDocente.Application.Mcp;
using GestorDocente.Domain;

namespace GestorDocente.Application;

public sealed partial class WorkspaceService
{
    public long? McpRevision => (store as IMcpWorkspaceStore)?.Revision;

    public async Task ApplyMcpGradesAsync(McpGradeProposal proposal)
    {
        var now = DateTimeOffset.UtcNow;
        if (proposal.ExpiresAt <= now)
            throw new AcademicValidationException("La propuesta venció. Solicita una vista previa nueva.");
        var target = CheckMcpTarget(proposal.CourseId, proposal.Cut, proposal.TargetId, proposal.Revision);
        if (proposal.SnapshotHash is { } snapshotHash && snapshotHash != McpSnapshot.Hash(Current))
            throw new AcademicValidationException("La materia cambió desde la vista previa. Prepara un lote nuevo.");
        var old = target.Grades.Where(g => g.ActivityId == proposal.TargetId).ToDictionary(g => g.StudentId, g => (decimal?)g.Value);
        if (proposal.Rows.Any(row => old.GetValueOrDefault(row.StudentId) != row.Before))
            throw new AcademicValidationException("Las notas cambiaron desde la vista previa.");

        var changes = proposal.Rows.ToArray();
        ValidateMcpChanges(changes);
        var receipt = new McpGradeReceipt(proposal.Id, proposal.CourseId, proposal.Cut, proposal.TargetId,
            proposal.Revision + 1, now, changes, Fingerprint: proposal.Fingerprint);
        await SaveMcpGradesAsync(receipt, undo: false);
    }

    public async Task RevertMcpGradesAsync(McpGradeReceipt receipt, DateTimeOffset now)
    {
        if (receipt.Reverted || receipt.CreatedAt > now || now - receipt.CreatedAt > McpGradeReceipt.UndoWindow)
            throw new AcademicValidationException("Esta operación ya se revirtió o venció su plazo de reversión.");
        var target = CheckMcpTarget(receipt.CourseId, receipt.Cut, receipt.TargetId, receipt.AppliedRevision);
        var current = target.Grades.Where(g => g.ActivityId == receipt.TargetId).ToDictionary(g => g.StudentId, g => (decimal?)g.Value);
        ValidateMcpChanges(receipt.Changes);
        if (receipt.Changes.Any(row => current.GetValueOrDefault(row.StudentId) != row.After))
            throw new AcademicValidationException("Hay cambios posteriores en las notas. Corrígelas desde SIGNA.");
        await SaveMcpGradesAsync(receipt, undo: true);
    }

    private AcademicCut CheckMcpTarget(string course, int cut, string targetId, long revision)
    {
        EnsureWritable();
        if (Current.IsDemo || McpRevision != revision || Current.CourseId != course)
            throw new AcademicValidationException("La materia cambió. Abre nuevamente la materia y revisa el corte.");
        EnsureCutEditable(cut);
        return GradePastePreview.FindTarget(Current, cut, targetId).Cut;
    }

    private void ValidateMcpChanges(IReadOnlyList<McpGradeChange> changes)
    {
        if (changes.Count is < 1 or > 5000 || changes.Select(row => row.StudentId).Distinct().Count() != changes.Count)
            throw new AcademicValidationException("El lote debe tener entre 1 y 5000 estudiantes distintos.");
        var studentIds = Current.Students.Select(student => student.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var row in changes)
        {
            if (!studentIds.Contains(row.StudentId))
                throw new AcademicValidationException("El lote contiene estudiantes que no pertenecen a la materia.");
            AcademicRules.ValidateGrade(row.After);
            if (row.Before is decimal before) AcademicRules.ValidateGrade(before);
        }
    }

    private Task SaveMcpGradesAsync(McpGradeReceipt receipt, bool undo)
    {
        var revisionStore = (IMcpWorkspaceStore)store;
        return ChangeAsync(receipt.Cut,
            cut => ReplaceGradeColumn(cut, receipt.TargetId, receipt.Changes.Select(row =>
                (row.StudentId, undo ? row.Before : row.After))),
            new(WorkspaceChangeKind.GradesBatch, receipt.Cut, ActivityId: receipt.TargetId),
            persist: workspace => revisionStore.SaveGradeOperation(workspace, receipt, undo));
    }
}
