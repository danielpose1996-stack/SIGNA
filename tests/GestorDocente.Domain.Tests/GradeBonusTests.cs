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

    [Theory]
    [InlineData(false,"3.75","4.00","3.80","1.14")]
    [InlineData(true,"3.875","4.125","3.825","1.1475")]
    public void Subactivity_bonuses_precede_the_average_and_the_group_bonus(bool weighted,string beforeBonus,string final,string cutGrade,string consolidated)
    {
        var group=new EvaluationGroup {Id="quices",Name="Quices",Weight=20,Mode=EvaluationMode.SubActivities,
            UseWeightedAverage=weighted,Activities=[new(){Id="q1",Name="Quiz 1",Weight=30},
                new(){Id="q2",Name="Quiz 2",Weight=10},new(){Id="q3",Name="Quiz 3",Weight=60}]};
        var cut=new AcademicCut {Number=1,Weight=30,Groups=[group,new(){Id="p",Name="Parcial",Weight=80}],
            Grades=[new("s","q1",3m),new("s","q2",3.5m),new("s","q3",4m),new("s","p",3.75m)],
            Bonuses=[new("q1",true,[new("s",0.75m)]),new("q2",false,[new("s",5m)]),new("quices",true,[new("s",0.25m)])]};
        var index=new AcademicCutReadIndex(cut);
        Assert.Equal(3m,index.Grade("s","q1"));
        Assert.Equal(3.75m,index.ActivityResult("s","q1").Final);
        Assert.Equal(3.5m,index.ActivityResult("s","q2").Final);
        Assert.Equal(Parse(beforeBonus),index.GroupResult(group,"s").BeforeBonus);
        Assert.Equal(Parse(final),index.Group(group,"s"));
        Assert.Equal(Parse(cutGrade),index.Cut("s"));
        Assert.Equal(index.Cut("s"),GradeCalculator.Cut(cut,"s"));
        var workspace=new AcademicWorkspace {Cuts=[cut,new(){Number=2,Weight=70}]};
        Assert.Equal(Parse(consolidated),GradeCalculator.Final(workspace,"s"));
    }

    [Fact]
    public void Each_target_caps_independently_and_pending_subactivities_do_not_take_points_until_graded()
    {
        var group=new EvaluationGroup {Id="t",Name="Talleres",Weight=100,Mode=EvaluationMode.SubActivities,
            Activities=[new(){Id="t1",Name="Taller 1"},new(){Id="t2",Name="Taller 2"}]};
        var cut=new AcademicCut {Groups=[group],Grades=[new("s","t1",4.75m)],
            Bonuses=[new("t1",true,[new("s",1m)]),new("t2",true,[new("s",2m)]),new("t",true,[new("s",3m)])]};
        var index=new AcademicCutReadIndex(cut);
        Assert.Equal(5m,index.ActivityResult("s","t1").Final);
        Assert.Null(index.ActivityResult("s","t2").Final);
        Assert.True(index.HasPendingGrades("s"));
        Assert.Equal(2.5m,index.GroupResult(group,"s").BeforeBonus);
        Assert.Equal(5m,index.Cut("s"));
        index.ApplyGrade("s","t2",0m);
        Assert.Equal(2m,index.ActivityResult("s","t2").Final);
        Assert.Equal(3.5m,index.GroupResult(group,"s").BeforeBonus);
        Assert.False(index.HasPendingGrades("s"));
    }

    private static decimal Parse(string value)=>decimal.Parse(value,System.Globalization.CultureInfo.InvariantCulture);
}
