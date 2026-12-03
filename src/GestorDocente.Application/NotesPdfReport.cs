using GestorDocente.Domain;

namespace GestorDocente.Application;

public interface INotesPdfExporter
{
    byte[] Export(NotesPdfReport report);
}

public enum NotesPdfFormat
{
    Detailed,
    Simplified
}

// Deliberate privacy boundary: no Student entity, internal IDs or contact fields.
public sealed record NotesPdfColumn(string Name,string GroupName,decimal Weight,int ShareCount=0,bool IsAverage=false,decimal? InternalWeight=null,bool IsWeighted=false)
{
    public bool IncludesBonus{get;init;}
    public string ShareLabel=>IsAverage ? IsWeighted ? "Promedio ponderado" : "Promedio simple"
        : InternalWeight is {} value ? $"{value.ToString("0.############################",System.Globalization.CultureInfo.GetCultureInfo("es-CO"))} % interno"
        : ShareCount>0 ? $"1/{ShareCount} del grupo" : IncludesBonus ? "Nota con bonificación" : "Nota directa";
    public string WeightLabel=>$"{Weight.ToString("0.##",System.Globalization.CultureInfo.GetCultureInfo("es-CO"))} % del corte";
    public string Header=>$"{Name}\n{(Name==GroupName ? "" : GroupName+" · ")}{WeightLabel}\n{ShareLabel}{(IncludesBonus && ShareCount>0 ? "\nNota ajustada" : "")}";
}
public sealed record NotesPdfStudent(string FullName,IReadOnlyList<decimal?> Grades,decimal? Total);
public sealed record NotesPdfReport(string Course,string Code,string Period,string Group,int Cut,
    IReadOnlyList<NotesPdfColumn> Columns,IReadOnlyList<NotesPdfStudent> Students)
{
    public NotesPdfFormat Format{get;init;}
    public bool IncludesBonuses{get;init;}
    public string CutName{get;init;}="";
    public string CutLabel=>CutName.Length==0 ? $"Corte {Cut}" : CutName;
}

public static class NotesPdfProjection
{
    public static NotesPdfReport Build(AcademicWorkspace workspace,int cutNumber,NotesPdfFormat format=NotesPdfFormat.Detailed)
    {
        var cut=workspace.Cuts.SingleOrDefault(c=>c.Number==cutNumber)
            ?? throw new AcademicValidationException("Selecciona un corte válido para el reporte de notas.");
        var index=new AcademicCutReadIndex(cut);
        var bonusTargets=cut.Bonuses.Where(bonus=>bonus.Enabled && bonus.Entries.Count>0).Select(bonus=>bonus.TargetId).ToHashSet();
        List<NotesPdfColumn> columns=[];List<Func<string,decimal?>> values=[];
        var groups=format==NotesPdfFormat.Simplified ? Enumerable.Empty<EvaluationGroup>() : cut.Groups;
        foreach(var group in groups)
        {
            if(group.Mode==EvaluationMode.Direct)
            {
                columns.Add(new NotesPdfColumn(group.Name,group.Name,group.Weight){IncludesBonus=bonusTargets.Contains(group.Id)});
                values.Add(student=>index.DisplayedDirectGrade(group,student));
            }
            else
            {
                foreach(var activity in group.Activities)
                {
                    columns.Add(new NotesPdfColumn(activity.Name,group.Name,group.Weight,group.Activities.Count,InternalWeight:group.UseWeightedAverage ? activity.Weight : null)
                        {IncludesBonus=bonusTargets.Contains(activity.Id)});
                    values.Add(student=>index.ActivityResult(student,activity.Id).Final);
                }
                columns.Add(new($"Promedio {group.Name}",group.Name,group.Weight,IsAverage:true,IsWeighted:group.UseWeightedAverage));
                values.Add(student=>index.Group(group,student));
            }
        }
        return new(workspace.CourseName,workspace.CourseCode,workspace.Period,workspace.GroupName,cutNumber,columns,
            workspace.Students.Select(student=>new NotesPdfStudent(student.FullName,values.Select(get=>get(student.Id)).ToArray(),index.Cut(student.Id))).ToArray())
            {CutName=cut.Name,Format=format,IncludesBonuses=cut.Groups.Any(group=>bonusTargets.Contains(group.Id) ||
                group.Activities.Any(activity=>bonusTargets.Contains(activity.Id)))};
    }

    internal static decimal? DisplayedDirectGrade(this AcademicCutReadIndex index,EvaluationGroup group,string student)
    {
        var result=index.GroupResult(group,student);
        return result.Bonus.HasValue ? result.Final : index.Grade(student,group.Id);
    }
}
