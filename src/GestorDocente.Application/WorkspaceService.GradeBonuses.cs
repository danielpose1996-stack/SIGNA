using GestorDocente.Domain;

namespace GestorDocente.Application;

public sealed partial class WorkspaceService
{
    public Task SaveGradeBonusesAsync(int number,string groupId,bool enabled,IReadOnlyList<StudentBonus> entries,AcademicWorkspace expectedSource)
    {
        EnsureWritable();EnsureCutEditable(number);
        if(!ReferenceEquals(Current,expectedSource))
            throw new AcademicValidationException("La materia cambió. Vuelve a abrir la bonificación para revisar los datos actuales.");
        if(!Cut(number).Groups.Any(group=>group.Id==groupId))
            throw new AcademicValidationException("La actividad ya no está disponible en este corte.");

        var values=entries.OrderBy(entry=>entry.StudentId,StringComparer.Ordinal).ToList();
        return ChangeAsync(number,cut=>
        {
            cut.Bonuses.RemoveAll(bonus=>bonus.GroupId==groupId);
            if(enabled || values.Count>0)cut.Bonuses.Add(new(groupId,enabled,values));
        },new(WorkspaceChangeKind.GradesBatch,number),unchanged:cut=>
        {
            var prior=cut.Bonuses.SingleOrDefault(bonus=>bonus.GroupId==groupId);
            return prior is null ? !enabled && values.Count==0 : prior.Enabled==enabled &&
                prior.Entries.OrderBy(entry=>entry.StudentId,StringComparer.Ordinal).SequenceEqual(values);
        });
    }
}
