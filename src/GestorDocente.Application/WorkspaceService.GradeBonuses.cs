using GestorDocente.Domain;

namespace GestorDocente.Application;

public sealed partial class WorkspaceService
{
    public Task SaveGradeBonusesAsync(int number,string targetId,bool enabled,IReadOnlyList<StudentBonus> entries,AcademicWorkspace expectedSource)
    {
        EnsureWritable();EnsureCutEditable(number);
        if(!ReferenceEquals(Current,expectedSource))
            throw new AcademicValidationException("La materia cambió. Vuelve a abrir la bonificación para revisar los datos actuales.");
        if(!Cut(number).Groups.Any(group=>group.Id==targetId || group.Activities.Any(activity=>activity.Id==targetId)))
            throw new AcademicValidationException("La actividad o subactividad ya no está disponible en este corte.");

        var values=entries.OrderBy(entry=>entry.StudentId,StringComparer.Ordinal).ToList();
        return ChangeAsync(number,cut=>
        {
            cut.Bonuses.RemoveAll(bonus=>bonus.TargetId==targetId);
            if(enabled || values.Count>0)cut.Bonuses.Add(new(targetId,enabled,values));
        },new(WorkspaceChangeKind.GradesBatch,number),unchanged:cut=>
        {
            var prior=cut.Bonuses.SingleOrDefault(bonus=>bonus.TargetId==targetId);
            return prior is null ? !enabled && values.Count==0 : prior.Enabled==enabled &&
                prior.Entries.OrderBy(entry=>entry.StudentId,StringComparer.Ordinal).SequenceEqual(values);
        });
    }
}
