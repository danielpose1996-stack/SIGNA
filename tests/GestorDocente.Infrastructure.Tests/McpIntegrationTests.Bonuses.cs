using System.Text.Json;
using GestorDocente.Application;
using GestorDocente.Application.Mcp;
using GestorDocente.Domain;
using GestorDocente.Infrastructure;
using Microsoft.Data.Sqlite;
using Signa.Mcp;
using Xunit;

namespace GestorDocente.Infrastructure.Tests;

public sealed partial class McpIntegrationTests
{
    [Fact]
    public async Task Mcp_bonuses_use_schema_eleven_and_preserve_original_grades_in_weighted_results_and_backups()
    {
        using var fixture=new Fixture();
        var (id,service)=await fixture.CourseAsync();
        await service.AddStudentAsync("Bruno ficticio");
        service.ConfigureGroups(1,[new(){Id="q",Name="Quices",Weight=100,Mode=EvaluationMode.SubActivities,
            UseWeightedAverage=true,Activities=[new(){Id="q1",Name="Quiz 1",Weight=40},new(){Id="q2",Name="Quiz 2",Weight=60}]}]);
        var ana=service.Current.Students[0].Id;
        var bruno=service.Current.Students[1].Id;
        await service.SetGradeAsync(1,ana,"q1",3m);
        await service.SetGradeAsync(1,ana,"q2",4m);
        await service.SetGradeAsync(1,bruno,"q1",2m);
        await service.SetGradeAsync(1,bruno,"q2",3m);
        var original=service.Cut(1).Grades.ToArray();
        var tools=new McpAcademicTools(fixture.Store);
        var course=await CourseRef(tools);
        var quiz=await BonusTarget(tools,course,"Quiz 1");
        var grouped=await tools.InvokeAsync(Request(McpTools.SetBonuses,new McpBonusSetArgs(
            course,1,quiz.Version,quiz.Target,true,ApplyToAll:true,Points:1m)));
        Assert.True(grouped.Success,grouped.Error);
        Assert.Equal("configured",grouped.Data.GetProperty("state").GetString());

        var activity=await BonusTarget(tools,course,"Quices");
        var roster=(await tools.InvokeAsync(Request(McpTools.Roster,new McpRosterArgs(course)))).Data.GetProperty("students");
        var studentRef=roster[0].GetProperty("studentRef").GetString()!;
        var assigned=await tools.InvokeAsync(Request(McpTools.SetBonuses,new McpBonusSetArgs(
            course,1,activity.Version,activity.Target,true,Rows:[new(studentRef,0.5m)])));
        Assert.True(assigned.Success,assigned.Error);
        activity=await BonusTarget(tools,course,"Quices");
        var details=await tools.InvokeAsync(Request(McpTools.Bonuses,new McpBonusQueryArgs(course,1,activity.Target)));
        Assert.True(details.Success,details.Error);
        Assert.DoesNotContain("doc-privado",details.Data.GetRawText());
        Assert.DoesNotContain("correo.test",details.Data.GetRawText());
        var row=details.Data.GetProperty("students")[0];
        Assert.Equal(3.6m,row.GetProperty("original").GetDecimal());
        Assert.Equal(4m,row.GetProperty("beforeBonus").GetDecimal());
        Assert.Equal(4.5m,row.GetProperty("result").GetDecimal());

        var saved=fixture.Store.ReadMcpCourse(id).Workspace;
        Assert.Equal(11,saved.SchemaVersion);
        Assert.Equal(original,saved.Cuts[0].Grades);
        Assert.Equal(4.5m,GradeCalculator.Cut(saved.Cuts[0],ana));
        Assert.Equal(3m,GradeCalculator.Cut(saved.Cuts[0],bruno));
        Assert.Equal(1.35m,GradeCalculator.Final(saved,ana));
        Assert.Equal(4.5m,NotesPdfProjection.Build(saved,1).Students[0].Total);
        var backup=Path.Combine(fixture.DirectoryPath,"bonos.aulabk");
        new LocalBackupService(fixture.Database,()=>false).Create(backup);
        var restored=Path.Combine(fixture.DirectoryPath,"restored.db");
        _=new SqliteCatalogStore(restored);
        new LocalBackupService(restored,()=>false).Restore(backup);
        Assert.Equal(JsonSerializer.Serialize(saved),JsonSerializer.Serialize(new CatalogService(new SqliteCatalogStore(restored)).Open(id).Current));
    }

    [Fact]
    public async Task Bonus_overwrites_disable_and_removal_require_the_confirmed_current_request()
    {
        using var fixture=new Fixture();
        var (id,service)=await fixture.CourseAsync();
        var student=Assert.Single(service.Current.Students).Id;
        await service.SetGradeAsync(1,student,"works",4.75m);
        var tools=new McpAcademicTools(fixture.Store);
        var course=await CourseRef(tools);
        var target=await BonusTarget(tools,course,"Taller ficticio");
        var initial=new McpBonusSetArgs(course,1,target.Version,target.Target,true,ApplyToAll:true,Points:0.5m);
        Assert.True((await tools.InvokeAsync(Request(McpTools.SetBonuses,initial))).Success);
        Assert.False((await tools.InvokeAsync(Request(McpTools.SetBonuses,initial))).Success);
        Assert.Equal(5m,GradeCalculator.Cut(fixture.Store.ReadMcpCourse(id).Workspace.Cuts[0],student));

        target=await BonusTarget(tools,course,"Taller ficticio");
        var edit=initial with {CutVersion=target.Version,TargetRef=target.Target,Points=0.25m};
        var before=fixture.Store.ReadMcpCourse(id);
        var preview=await tools.InvokeAsync(Request(McpTools.SetBonuses,edit));
        Assert.Equal("confirmation_required",preview.Data.GetProperty("state").GetString());
        Assert.Equal(before.Revision,fixture.Store.ReadMcpCourse(id).Revision);
        var confirmation=preview.Data.GetProperty("confirmationRef").GetString()!;
        var wrong=await tools.InvokeAsync(Request(McpTools.SetBonuses,edit with {OverwriteExisting=true,ConfirmationRef=new string('0',32)}));
        Assert.Equal("confirmation_required",wrong.Data.GetProperty("state").GetString());
        var confirmed=await tools.InvokeAsync(Request(McpTools.SetBonuses,edit with {OverwriteExisting=true,ConfirmationRef=confirmation}));
        Assert.Equal("configured",confirmed.Data.GetProperty("state").GetString());

        target=await BonusTarget(tools,course,"Taller ficticio");
        var disable=new McpBonusSetArgs(course,1,target.Version,target.Target,false);
        await ConfirmBonus(tools,disable);
        var saved=fixture.Store.ReadMcpCourse(id).Workspace;
        Assert.False(saved.Cuts[0].Bonuses.Single().Enabled);
        Assert.Equal(0.25m,saved.Cuts[0].Bonuses.Single().Entries.Single().Points);
        Assert.Equal(4.75m,GradeCalculator.Cut(saved.Cuts[0],student));

        target=await BonusTarget(tools,course,"Taller ficticio");
        await ConfirmBonus(tools,new(course,1,target.Version,target.Target,true,ApplyToAll:true));
        Assert.Empty(fixture.Store.ReadMcpCourse(id).Workspace.Cuts[0].Bonuses.Single().Entries);
        var reopened=new CatalogService(fixture.Store).Open(id);
        await reopened.SetCutLockedAsync(1,true);
        target=await BonusTarget(tools,course,"Taller ficticio");
        var blocked=await tools.InvokeAsync(Request(McpTools.SetBonuses,initial with {CutVersion=target.Version,TargetRef=target.Target}));
        Assert.False(blocked.Success);
        Assert.Contains("bloqueado",blocked.Error!);
    }

    [Fact]
    public async Task Invalid_bonus_entries_and_foreign_targets_do_not_write()
    {
        using var fixture=new Fixture();
        var (id,_)=await fixture.CourseAsync();
        var tools=new McpAcademicTools(fixture.Store);
        var course=await CourseRef(tools);
        var target=await BonusTarget(tools,course,"Taller ficticio");
        var student=(await tools.InvokeAsync(Request(McpTools.Roster,new McpRosterArgs(course))))
            .Data.GetProperty("students")[0].GetProperty("studentRef").GetString()!;
        var before=fixture.Store.ReadMcpCourse(id);
        var valid=new McpBonusSetArgs(course,1,target.Version,target.Target,true,Rows:[new(student,0.5m)]);
        foreach(var invalid in new[]{
            valid with {Rows=[new(student,5.01m)]},
            valid with {Rows=[new(student,-0.1m)]},
            valid with {Rows=[new(student,1m),new(student,2m)]},
            valid with {Rows=[new(new string('0',32),1m)]},
            valid with {ApplyToAll=true,Points=1m},
            valid with {TargetRef=new string('0',32)},
            valid with {CutVersion=new string('0',32)}
        })
        {
            Assert.False((await tools.InvokeAsync(Request(McpTools.SetBonuses,invalid))).Success);
            Assert.Equal(before.Revision,fixture.Store.ReadMcpCourse(id).Revision);
        }
        var malformed=new {courseRef=course,cut=1,cutVersion=target.Version,targetRef=target.Target,enabled=true,
            rows=new[]{new{studentRef=student,points="0.5"}}};
        Assert.False((await tools.InvokeAsync(Request(McpTools.SetBonuses,malformed))).Success);
        Assert.True((await tools.InvokeAsync(Request(McpTools.SetBonuses,valid))).Success);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    public async Task Reading_an_old_profile_does_not_migrate_it_and_writing_requests_a_desktop_upgrade(int version)
    {
        using var fixture=new Fixture();
        var (id,service)=await fixture.CourseAsync();
        var legacy=WorkspaceService.Clone(service.Current);
        legacy.SchemaVersion=version;
        using(var connection=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=fixture.Database,Pooling=false}.ToString()))
        {
            connection.Open();
            using var command=connection.CreateCommand();
            command.CommandText="UPDATE course_workspaces SET schema_version=$version,payload=$payload WHERE course_id=$id";
            command.Parameters.AddWithValue("$version",version);
            command.Parameters.AddWithValue("$payload",JsonSerializer.Serialize(legacy));
            command.Parameters.AddWithValue("$id",id);
            command.ExecuteNonQuery();
        }
        var before=File.ReadAllBytes(fixture.Database);
        var tools=new McpAcademicTools(SqliteCatalogStore.OpenExisting(fixture.Database));
        var course=await CourseRef(tools);
        var target=await BonusTarget(tools,course,"Taller ficticio");
        var rejected=await tools.InvokeAsync(Request(McpTools.SetBonuses,new McpBonusSetArgs(course,1,target.Version,target.Target,true)));
        Assert.False(rejected.Success);
        Assert.Contains("actualizar",rejected.Error!);
        Assert.Equal(before,File.ReadAllBytes(fixture.Database));
        Assert.Equal(version,fixture.Store.OpenCourse(id).Load()!.SchemaVersion);
    }

    private static async Task<(string Target,string Version)> BonusTarget(McpAcademicTools tools,string course,string name)
    {
        var reply=await tools.InvokeAsync(Request(McpTools.Bonuses,new McpBonusQueryArgs(course,1)));
        Assert.True(reply.Success,reply.Error);
        return (reply.Data.GetProperty("targets").EnumerateArray().Single(item=>item.GetProperty("name").GetString()==name)
            .GetProperty("targetRef").GetString()!,reply.Data.GetProperty("cutVersion").GetString()!);
    }

    private static async Task ConfirmBonus(McpAcademicTools tools,McpBonusSetArgs args)
    {
        var preview=await tools.InvokeAsync(Request(McpTools.SetBonuses,args));
        Assert.True(preview.Success,preview.Error);
        Assert.Equal("confirmation_required",preview.Data.GetProperty("state").GetString());
        var applied=await tools.InvokeAsync(Request(McpTools.SetBonuses,args with {
            OverwriteExisting=true,ConfirmationRef=preview.Data.GetProperty("confirmationRef").GetString()}));
        Assert.True(applied.Success,applied.Error);
        Assert.Equal("configured",applied.Data.GetProperty("state").GetString());
    }
}
