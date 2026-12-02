using System.Text.Json;
using System.Text.Json.Nodes;
using GestorDocente.Application;
using GestorDocente.Domain;
using Xunit;

namespace GestorDocente.Application.Tests;

public sealed class GradeBonusLifecycleTests
{
    [Fact]
    public async Task Version_nine_loads_and_mode_changes_and_student_removal_keep_bonuses_separate_from_grades()
    {
        var legacy=JsonSerializer.SerializeToNode(DemoWorkspaceFactory.Create())!.AsObject();
        legacy["SchemaVersion"]=9;
        foreach(var cut in legacy["Cuts"]!.AsArray())cut!.AsObject().Remove("Bonuses");
        var service=new WorkspaceService(new Store(WorkspaceIntegrity.Deserialize(legacy.ToJsonString())));
        Assert.Empty(service.Cut(1).Bonuses);
        var original=GradeCalculator.Group(service.Cut(1),service.Cut(1).Groups[0],"s1");
        var previous=service.Current;
        await service.SaveGradeBonusesAsync(1,"t",true,[new("s1",0.25m)],previous);
        await Assert.ThrowsAsync<AcademicValidationException>(()=>service.SaveGradeBonusesAsync(1,"t",true,[],previous));

        var groups=WorkspaceService.Clone(service.Cut(1).Groups);
        groups[0].Mode=EvaluationMode.Direct;groups[0].Activities.Clear();
        service.ConfigureGroups(1,groups);
        var group=service.Cut(1).Groups[0];
        var index=new AcademicCutReadIndex(service.Cut(1));
        Assert.Equal(original,index.Grade("s1","t"));
        Assert.Equal(original+0.25m,index.Group(group,"s1"));
        Assert.Equal(index.Group(group,"s1"),NotesPdfProjection.Build(service.Current,1).Students[0].Grades[0]);
        await service.DeleteStudentAsync(service.PreviewStudentDeletion("s1"),confirmed:true);
        Assert.Empty(service.Cut(1).Bonuses.Single().Entries);
    }

    private sealed class Store(AcademicWorkspace value):IWorkspaceStore
    {
        public AcademicWorkspace Load()=>value;
        public void Save(AcademicWorkspace next){}
    }
}
