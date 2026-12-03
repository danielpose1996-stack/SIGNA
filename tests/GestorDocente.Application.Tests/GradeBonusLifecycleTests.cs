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

    [Fact]
    public async Task Version_ten_keeps_group_bonuses_and_retired_subactivities_keep_their_own_values()
    {
        var legacy=DemoWorkspaceFactory.Create();
        legacy.SchemaVersion=10;
        legacy.Cuts[0].Bonuses.Add(new("t",true,[new("s1",0.25m)]));
        var payload=JsonSerializer.Serialize(legacy);
        Assert.Contains("\"GroupId\":\"t\"",payload);
        var service=new WorkspaceService(new Store(WorkspaceIntegrity.Deserialize(payload)));
        Assert.Equal(AcademicWorkspace.CurrentSchemaVersion,service.Current.SchemaVersion);
        var original=new AcademicCutReadIndex(service.Cut(1)).Grade("s1","t1");
        await service.SaveGradeBonusesAsync(1,"t1",true,[new("s1",0.5m)],service.Current);

        var index=new AcademicCutReadIndex(service.Cut(1));
        Assert.Equal(original,index.Grade("s1","t1"));
        var effective=index.ActivityResult("s1","t1").Final;
        Assert.Equal(original+0.5m,effective);
        var pdf=NotesPdfProjection.Build(service.Current,1);
        Assert.True(pdf.IncludesBonuses);
        Assert.Contains("Nota ajustada",pdf.Columns[0].Header);
        Assert.Equal(effective,pdf.Students[0].Grades[0]);
        Assert.Equal(effective,AcademicReportProjection.Build(service.Current,1,AcademicReportKind.Notes).Rows[0][3]);

        service.RemoveActivity(1,"t1");
        Assert.Contains(service.Cut(1).Bonuses,bonus=>bonus.TargetId=="t1");
        await Assert.ThrowsAsync<AcademicValidationException>(()=>service.SaveGradeBonusesAsync(1,"t1",true,[],service.Current));
        await service.RestoreActivityAsync(1,"t1");
        Assert.Equal(effective,new AcademicCutReadIndex(service.Cut(1)).ActivityResult("s1","t1").Final);
        await service.SaveGradeBonusesAsync(1,"t1",true,[],service.Current);
        Assert.Equal(original,new AcademicCutReadIndex(service.Cut(1)).ActivityResult("s1","t1").Final);
        Assert.Equal(0.25m,service.Cut(1).Bonuses.Single(bonus=>bonus.TargetId=="t").Entries[0].Points);
    }

    [Fact]
    public async Task A_bonus_batch_is_atomic_and_rejects_invalid_locked_and_stale_edits()
    {
        var store=new Store(DemoWorkspaceFactory.Create());
        var service=new WorkspaceService(store);
        var before=service.Current;
        ActivityBonus[] changes=[new("t1",true,[new("s1",0.5m)]),new("t",true,[new("s1",0.25m)])];
        var invalid=changes.Append(new ActivityBonus("q",true,[new("s1",5.1m)])).ToArray();
        await Assert.ThrowsAsync<AcademicValidationException>(()=>service.SaveGradeBonusBatchAsync(1,invalid,before));
        Assert.Same(before,service.Current);
        Assert.Equal(0,store.Saves);

        store.Fail=true;
        await Assert.ThrowsAsync<IOException>(()=>service.SaveGradeBonusBatchAsync(1,changes,before));
        Assert.Same(before,service.Current);
        store.Fail=false;
        await service.SaveGradeBonusBatchAsync(1,changes,before);
        Assert.Equal(1,store.Saves);
        Assert.Equal(before.Cuts[0].Grades,service.Cut(1).Grades);
        var applied=new AcademicCutReadIndex(service.Cut(1)).GroupResult(service.Cut(1).Groups[0],"s1");
        Assert.Equal(applied.Original+0.5m/3m+0.25m,applied.Final);
        await Assert.ThrowsAsync<AcademicValidationException>(()=>service.SaveGradeBonusBatchAsync(1,changes,before));

        var duplicate=new[]{changes[0],changes[0]};
        await Assert.ThrowsAsync<AcademicValidationException>(()=>service.SaveGradeBonusBatchAsync(1,duplicate,service.Current));
        await service.SetCutLockedAsync(1,true);
        await Assert.ThrowsAsync<AcademicValidationException>(()=>service.SaveGradeBonusBatchAsync(1,changes,service.Current));
    }

    private sealed class Store(AcademicWorkspace value):IWorkspaceStore
    {
        public int Saves{get;private set;}
        public bool Fail{get;set;}
        public AcademicWorkspace Load()=>value;
        public void Save(AcademicWorkspace next)
        {
            if(Fail)throw new IOException("Fallo de almacenamiento ficticio.");
            Saves++;
        }
    }
}
