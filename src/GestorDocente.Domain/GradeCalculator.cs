namespace GestorDocente.Domain;

public readonly record struct ActivityGradeResult(decimal? Original, decimal? Bonus)
{
    public decimal? AverageWithSubactivityBonuses{get;init;}
    public decimal? BeforeBonus=>AverageWithSubactivityBonuses ?? Original;
    public decimal? Final=>BeforeBonus is {} value ? Math.Min(5m,value+(Bonus ?? 0m)) : null;
}

public static class GradeCalculator
{
    public static decimal? Final(AcademicWorkspace workspace,string studentId)
    {
        return Final(workspace.Cuts.Select(c=>(Cut(c,studentId),c.Weight)),workspace.CutWeightsPending);
    }
    public static decimal? Final(IEnumerable<(decimal? Grade,decimal Weight)> cutResults,bool weightsPending=false)
    {
        var results=cutResults.ToArray();
        AcademicRules.ValidateCutWeightValues(results.Select(c=>c.Weight).ToArray());
        foreach(var result in results)if(result.Grade is {} value)AcademicRules.ValidateGrade(value);
        if(weightsPending)return null;
        AcademicRules.ValidateCutWeights(results.Select(c=>c.Weight));
        return results.Sum(c=>(c.Grade ?? 0m)*c.Weight/100m);
    }
    public static decimal? Group(AcademicCut cut,EvaluationGroup group,string studentId)
    {
        return CalculateGroupResult(group,id=>Value(cut,studentId,id),id=>
            cut.Bonuses.SingleOrDefault(item=>item.TargetId==id && item.Enabled)
                ?.Entries.SingleOrDefault(item=>item.StudentId==studentId)?.Points).Final;
    }
    internal static ActivityGradeResult CalculateActivityResult(decimal? original,decimal? bonus)
    {
        if(bonus is {} points)AcademicRules.ValidateGrade(points);
        return new(original,bonus);
    }
    internal static ActivityGradeResult CalculateGroupResult(EvaluationGroup group,Func<string,decimal?> gradeFor,Func<string,decimal?> bonusFor)
    {
        var bonus=bonusFor(group.Id);
        if(group.Mode==EvaluationMode.Direct)return CalculateActivityResult(gradeFor(group.Id) ?? 0m,bonus);
        if(group.Activities.Count==0)return CalculateActivityResult(null,bonus);
        if(group.UseWeightedAverage)AcademicRules.ValidateSubactivityWeights(group);
        decimal original=0,adjusted=0;
        bool hasSubactivityBonus=false;
        foreach(var activity in group.Activities)
        {
            var result=CalculateActivityResult(gradeFor(activity.Id),bonusFor(activity.Id));
            decimal originalGrade=result.Original ?? 0m,adjustedGrade=result.Final ?? 0m;
            hasSubactivityBonus|=result.Original.HasValue && result.Bonus.HasValue;
            original+=group.UseWeightedAverage ? originalGrade*activity.Weight!.Value/100m : originalGrade;
            adjusted+=group.UseWeightedAverage ? adjustedGrade*activity.Weight!.Value/100m : adjustedGrade;
        }
        if(!group.UseWeightedAverage)
        {
            original/=group.Activities.Count;
            adjusted/=group.Activities.Count;
        }
        return CalculateActivityResult(original,bonus) with {AverageWithSubactivityBonuses=hasSubactivityBonus ? adjusted : null};
    }
    private static decimal? Value(AcademicCut cut,string studentId,string id)
    {
        var grade=cut.Grades.SingleOrDefault(x=>x.StudentId==studentId && x.ActivityId==id);
        if(grade is not null)AcademicRules.ValidateGrade(grade.Value);
        return grade?.Value;
    }
    public static decimal? Cut(AcademicCut cut,string studentId)
    {
        if(cut.Groups.Count==0)return null;
        try{AcademicRules.ValidateGroups(cut.Groups,true);}catch(AcademicValidationException){return null;}
        decimal total=0;
        foreach(var group in cut.Groups)
        {
            var value=Group(cut,group,studentId);
            if(value is null)return null;
            total+=value.Value*group.Weight/100;
        }
        return total;
    }
}
