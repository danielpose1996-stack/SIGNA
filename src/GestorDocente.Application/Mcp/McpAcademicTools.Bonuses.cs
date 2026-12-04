using System.Text.Json;
using GestorDocente.Domain;
using Signa.Mcp;

namespace GestorDocente.Application.Mcp;

public sealed partial class McpAcademicTools
{
    private sealed record BonusDestination(EvaluationGroup Group,string Id,string Name,bool IsSubactivity);

    private McpWireReply GradeBonuses(McpBonusQueryArgs args)
    {
        var snapshot=store.ReadMcpCourse(ResolveCourse(args.CourseRef));
        var workspace=snapshot.Workspace;
        var cut=workspace.Cuts.SingleOrDefault(item=>item.Number==args.Cut)
            ?? throw new AcademicValidationException("El corte no existe en la materia.");
        var version=EditVersion(workspace,snapshot.Revision,cut.Number);
        if(args.TargetRef is null)
        {
            var targets=Page(BonusDestinations(cut),args.Offset);
            return McpWireReply.Ok(new
            {
                course=Course(workspace),cut=cut.Number,label=Label(cut.Label),cut.IsLocked,cutVersion=version,
                nextOffset=NextOffset(args.Offset,targets.Length),
                targets=targets.Take(PageSize).Select(target=>
                {
                    var bonus=cut.Bonuses.SingleOrDefault(item=>item.TargetId==target.Id);
                    return new
                    {
                        targetRef=BonusReference(workspace.CourseId,snapshot.Revision,cut.Number,target.Id),
                        name=Label(target.Name),activity=Label(target.Group.Name),target.IsSubactivity,
                        enabled=bonus?.Enabled ?? false,assignedStudents=bonus?.Entries.Count ?? 0
                    };
                })
            });
        }
        var selected=ResolveBonusTarget(workspace,snapshot.Revision,cut,args.TargetRef);
        var policy=cut.Bonuses.SingleOrDefault(item=>item.TargetId==selected.Id);
        var assigned=policy?.Entries.ToDictionary(entry=>entry.StudentId,entry=>(decimal?)entry.Points);
        var index=new AcademicCutReadIndex(cut);
        var students=StudentPage(workspace,args.Offset);
        return McpWireReply.Ok(new
        {
            course=Course(workspace),cut=cut.Number,label=Label(cut.Label),cut.IsLocked,cutVersion=version,
            args.TargetRef,name=Label(selected.Name),selected.IsSubactivity,enabled=policy?.Enabled ?? false,
            nextOffset=NextOffset(args.Offset,students.Length),
            students=students.Take(PageSize).Select(student=>
            {
                var result=selected.IsSubactivity ? index.ActivityResult(student.Id,selected.Id) : index.GroupResult(selected.Group,student.Id);
                return new
                {
                    studentRef=StudentRef(workspace.CourseId,student.Id),name=Label(student.FullName),
                    original=result.Original,points=assigned?.GetValueOrDefault(student.Id),
                    beforeBonus=result.BeforeBonus,result=result.Final,cutGrade=index.Cut(student.Id)
                };
            })
        });
    }

    private async Task<McpWireReply> SetGradeBonusesAsync(McpBonusSetArgs args)
    {
        var service=OpenCourse(ResolveCourse(args.CourseRef));
        EnsureEditVersion(service,args.CutVersion,"Consulta nuevamente las bonificaciones de ese corte.",args.Cut);
        var cut=service.Cut(args.Cut);
        if(cut.IsLocked)return McpWireReply.Fail("El corte está bloqueado.");
        var target=ResolveBonusTarget(service.Current,service.McpRevision!.Value,cut,args.TargetRef);
        if(args.Points is <0 or >5 || args.ApplyToAll && args.Rows is not null || !args.ApplyToAll && args.Points is not null)
            return McpWireReply.Fail("Usa rows para puntos individuales o applyToAll y points para todo el grupo, con valores entre 0 y 5.");
        var updates=ResolveBonusRows(service.Current,args);
        var prior=cut.Bonuses.SingleOrDefault(item=>item.TargetId==target.Id);
        var entries=prior?.Entries.ToDictionary(entry=>entry.StudentId,entry=>entry.Points) ?? [];
        var affected=entries.Keys.Where(student=>updates.TryGetValue(student,out var value) && value!=entries[student]).ToHashSet();
        if(prior is not null && prior.Enabled!=args.Enabled)affected.UnionWith(entries.Keys);
        var confirmation=Alias("bonus-overwrite",JsonSerializer.Serialize(new
        {
            args.CutVersion,args.TargetRef,args.Enabled,args.ApplyToAll,
            rows=updates.OrderBy(row=>row.Key,StringComparer.Ordinal)
        },McpWire.Json));
        if(affected.Count>0 && (!args.OverwriteExisting || args.ConfirmationRef!=confirmation))
            return McpWireReply.Ok(new
            {
                state="confirmation_required",args.CourseRef,args.Cut,args.TargetRef,overwrites=affected.Count,confirmationRef=confirmation
            });
        foreach(var (student,points) in updates)
        {
            if(points is {} value)entries[student]=value;
            else entries.Remove(student);
        }
        var source=service.Current;
        await service.SaveGradeBonusesAsync(args.Cut,target.Id,args.Enabled,
            entries.Select(entry=>new StudentBonus(entry.Key,entry.Value)).ToArray(),source);
        return McpWireReply.Ok(new
        {
            state=ReferenceEquals(source,service.Current) ? "unchanged" : "configured",
            args.CourseRef,args.Cut,args.TargetRef,args.Enabled,assignedStudents=entries.Count
        });
    }

    private Dictionary<string,decimal?> ResolveBonusRows(AcademicWorkspace workspace,McpBonusSetArgs args)
    {
        if(args.ApplyToAll)return workspace.Students.ToDictionary(student=>student.Id,_=>args.Points,StringComparer.Ordinal);
        Dictionary<string,decimal?> updates=new(StringComparer.Ordinal);
        if(args.Rows is null)return updates;
        if(args.Rows.Length is <1 or >5000)
            throw new AcademicValidationException("Envía entre 1 y 5000 estudiantes distintos con puntos entre 0 y 5 o null para retirarlos.");
        var students=workspace.Students.ToDictionary(student=>StudentRef(workspace.CourseId,student.Id),student=>student.Id,StringComparer.Ordinal);
        foreach(var row in args.Rows)
        {
            if(row?.StudentRef is not {} reference || !students.TryGetValue(reference,out var student))
                throw new AcademicValidationException("La referencia de estudiante no pertenece a esta materia. Consulta la lista actual.");
            if(row.Points is {} points)AcademicRules.ValidateGrade(points);
            if(!updates.TryAdd(student,row.Points))throw new AcademicValidationException("El lote repite un estudiante.");
        }
        return updates;
    }

    private BonusDestination ResolveBonusTarget(AcademicWorkspace workspace,long revision,AcademicCut cut,string reference)
        =>BonusDestinations(cut).SingleOrDefault(target=>BonusReference(workspace.CourseId,revision,cut.Number,target.Id)==reference)
            ?? throw new AcademicValidationException("El destino cambió o no corresponde a este corte. Consulta sus bonificaciones otra vez.");

    private static IEnumerable<BonusDestination> BonusDestinations(AcademicCut cut)
        =>cut.Groups.SelectMany(group=>group.Activities.Select(activity=>new BonusDestination(group,activity.Id,activity.Name,true))
            .Prepend(new(group,group.Id,group.Name,false)));

    private string BonusReference(string course,long revision,int cut,string target)
        =>Alias("bonus-target",FormattableString.Invariant($"{course}:{revision}:{cut}:{target}"));
}
