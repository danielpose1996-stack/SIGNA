using GestorDocente.Domain;

namespace GestorDocente.Application;

public sealed partial class WorkspaceService
{
    public Task SaveGradeBonusesAsync(int number,string targetId,bool enabled,IReadOnlyList<StudentBonus> entries,AcademicWorkspace expectedSource)
        =>SaveGradeBonusBatchAsync(number,[new(targetId,enabled,entries.ToList())],expectedSource);

    public Task SaveGradeBonusBatchAsync(int number,IReadOnlyList<ActivityBonus> changes,AcademicWorkspace expectedSource)
    {
        EnsureWritable();EnsureCutEditable(number);
        if(!ReferenceEquals(Current,expectedSource))
            throw new AcademicValidationException("La materia cambió. Vuelve a abrir la bonificación para revisar los datos actuales.");
        if(changes.Any(item=>item is null || item.Entries is null || item.Entries.Any(entry=>entry is null)) ||
           changes.Select(item=>item.TargetId).Distinct(StringComparer.Ordinal).Count()!=changes.Count)
            throw new AcademicValidationException("Revisa las bonificaciones. Incluye una sola configuración por actividad o subactividad.");

        var cut=Cut(number);
        var targets=cut.Groups.SelectMany(group=>group.Activities.Select(activity=>activity.Id).Prepend(group.Id)).ToHashSet(StringComparer.Ordinal);
        if(changes.Any(item=>!targets.Contains(item.TargetId)))
            throw new AcademicValidationException("La actividad o subactividad ya no está disponible en este corte.");
        var values=changes.Select(item=>new ActivityBonus(item.TargetId,item.Enabled,
            item.Entries.OrderBy(entry=>entry.StudentId,StringComparer.Ordinal).ToList())).ToArray();
        return ChangeAsync(number,cut=>
        {
            foreach(var value in values)
            {
                cut.Bonuses.RemoveAll(bonus=>bonus.TargetId==value.TargetId);
                if(value.Enabled || value.Entries.Count>0)cut.Bonuses.Add(value);
            }
        },new(WorkspaceChangeKind.GradesBatch,number),unchanged:cut=>values.All(value=>
        {
            var prior=cut.Bonuses.SingleOrDefault(bonus=>bonus.TargetId==value.TargetId);
            return prior is null ? !value.Enabled && value.Entries.Count==0 : prior.Enabled==value.Enabled &&
                prior.Entries.OrderBy(entry=>entry.StudentId,StringComparer.Ordinal).SequenceEqual(value.Entries);
        }));
    }
}
