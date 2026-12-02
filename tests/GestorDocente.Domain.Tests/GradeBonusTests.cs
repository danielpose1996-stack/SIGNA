using GestorDocente.Domain;
using Xunit;

namespace GestorDocente.Domain.Tests;

public sealed class GradeBonusTests
{
    [Theory]
    [InlineData(false, "3.5", "4.0", "4.0")]
    [InlineData(true, "3.75", "4.25", "4.05")]
    public void Bonus_is_added_after_the_group_average_and_before_its_cut_weight(bool weighted, string baseline, string adjusted, string cutGrade)
    {
        var group = new EvaluationGroup { Id="quices", Name="Quices", Weight=20, Mode=EvaluationMode.SubActivities,
            UseWeightedAverage=weighted, Activities=[new(){Id="q1",Name="Quiz 1",Weight=0},new(){Id="q2",Name="Quiz 2",Weight=50},new(){Id="q3",Name="Quiz 3",Weight=50}] };
        var cut = new AcademicCut { Groups=[group,new(){Id="p",Name="Parcial",Weight=80}],
            Grades=[new("s","q1",3),new("s","q2",3.5m),new("s","q3",4),new("s","p",4)],
            Bonuses=[new("quices",true,[new("s",0.5m)])] };
        var index = new AcademicCutReadIndex(cut);
        var result = index.GroupResult(group,"s");
        Assert.Equal(Parse(baseline),result.Original);
        Assert.Equal(0.5m,result.Bonus);
        Assert.Equal(Parse(adjusted),result.Final);
        Assert.Equal(Parse(cutGrade),index.Cut("s"));
        Assert.Equal(index.Cut("s"),GradeCalculator.Cut(cut,"s"));
        Assert.Equal(new[]{3m,3.5m,4m,4m},cut.Grades.Select(grade=>grade.Value));
    }

    [Theory]
    [InlineData(true,5)]
    [InlineData(false,4.8)]
    public void Bonus_is_capped_or_preserved_without_effect_when_disabled(bool enabled,double expected)
    {
        var group=new EvaluationGroup {Id="p",Name="Parcial",Weight=100};
        var cut=new AcademicCut {Groups=[group],Grades=[new("s","p",4.8m)],Bonuses=[new("p",enabled,[new("s",2m)])]};
        var index=new AcademicCutReadIndex(cut);
        Assert.Equal((decimal)expected,index.Group(group,"s"));
        Assert.Equal(4.8m,index.Grade("s","p"));
        Assert.True(index.HasPendingGrades("otro"));
        Assert.Null(index.Grade("otro","p"));
    }

    private static decimal Parse(string value)=>decimal.Parse(value,System.Globalization.CultureInfo.InvariantCulture);
}
