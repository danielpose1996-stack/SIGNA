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
    public async Task A_new_course_can_register_students_create_activities_and_load_grades_entirely_via_mcp()
    {
        using var fixture = new Fixture();
        var catalog = new CatalogService(fixture.Store);
        var semester = catalog.CreateSemester(2027, 1);
        var tools = new McpAcademicTools(fixture.Store);
        var semesterRef = (await tools.InvokeAsync(Request(McpTools.Semesters, new { }))).Data.GetProperty("semesters")[0]
            .GetProperty("semesterRef").GetString()!;
        var created = await tools.InvokeAsync(Request(McpTools.CreateCourse, new
        {
            semesterRef, code = "F01", name = "Seminario ficticio", school = "Ciencias", group = "Diurno"
        }));
        var course = created.Data.GetProperty("course").GetProperty("courseRef").GetString()!;
        var id = Assert.Single(catalog.Courses(semester.Id)).Id;

        var rosterVersion = await Version(tools, course);
        var registration = new
        {
            courseRef = course, rosterVersion,
            students = new[] { new { name = "Ana ficticia", document = "doc-prueba" }, new { name = "Eva ficticia", document = "" } }
        };
        var added = await tools.InvokeAsync(Request("signa_register_students", registration));
        Assert.True(added.Success, added.Error);
        Assert.Equal(2, added.Data.GetProperty("added").GetInt32());
        Assert.DoesNotContain("doc-prueba", added.Data.GetRawText());
        Assert.DoesNotContain("ficticia", added.Data.GetRawText());
        Assert.False((await tools.InvokeAsync(Request("signa_register_students", registration))).Success);

        var cutVersion = await Version(tools, course, 1);
        var configured = await tools.InvokeAsync(Request("signa_create_activities", new
        {
            courseRef = course, cut = 1, cutVersion,
            activities = new object[]
            {
                new { name = "Nota directa", weight = 25m },
                new { name = "Talleres", weight = 35m, subactivities = new[] { new { name = "Práctica" } } },
                new { name = "Parcial", weight = 40m, subactivities = new[] { new { name = "Teoría", weight = 100m } } }
            }
        }));
        Assert.True(configured.Success, configured.Error);
        Assert.Equal(3, configured.Data.GetProperty("created").GetInt32());

        var roster = (await tools.InvokeAsync(Request(McpTools.Roster, new McpRosterArgs(course)))).Data.GetProperty("students");
        Assert.Equal(2, roster.GetArrayLength());
        var ana = roster.EnumerateArray().Single(row => row.GetProperty("name").GetString() == "Ana ficticia")
            .GetProperty("studentRef").GetString()!;
        foreach (var (name, grade) in new[] { ("Nota directa", 0m), ("Práctica", 4.25m), ("Teoría", 5m) })
        {
            var summary = await tools.InvokeAsync(Request(McpTools.Summary, new McpSummaryArgs(course, Cut: 1)));
            var target = summary.Data.GetProperty("targets").EnumerateArray()
                .Single(row => row.GetProperty("name").GetString() == name).GetProperty("targetRef").GetString()!;
            var operationId = Guid.NewGuid();
            var prepared = await tools.InvokeAsync(Request(McpTools.Prepare, new McpPrepareArgs(course, target, operationId, [new(ana, grade)])));
            Assert.True(prepared.Success, prepared.Error);
            var applied = await tools.InvokeAsync(Request(McpTools.Apply, new McpApplyArgs(operationId)));
            Assert.True(applied.Success, applied.Error);
        }

        var saved = SqliteCatalogStore.OpenExisting(fixture.Database).ReadMcpCourse(id).Workspace;
        Assert.Equal(2, saved.Students.Count);
        Assert.Equal(nameof(EvaluationMode.Direct), saved.Cuts[0].Groups[0].Mode.ToString());
        Assert.False(saved.Cuts[0].Groups[1].UseWeightedAverage);
        Assert.True(saved.Cuts[0].Groups[2].UseWeightedAverage);
        Assert.Equal(new[] { 0m, 4.25m, 5m }, saved.Cuts[0].Grades.Select(row => row.Value).OrderBy(value => value));
        Assert.All(saved.Cuts, cut => Assert.Empty(cut.Attendance));
        Assert.All(saved.Cuts.Skip(1), cut => Assert.Empty(cut.Groups));
    }

    [Fact]
    public async Task Invalid_roster_rows_and_foreign_or_stale_versions_leave_the_roster_unchanged()
    {
        using var fixture = new Fixture();
        var (id, service) = await fixture.CourseAsync();
        var tools = new McpAcademicTools(fixture.Store);
        var course = await CourseRef(tools);
        var rosterVersion = await Version(tools, course);
        var registration = new
        {
            courseRef = course, rosterVersion,
            students = new[] { new { name = "Eva ficticia", document = "nuevo" }, new { name = "Otra persona", document = "doc-privado" } }
        };
        var rejected = await tools.InvokeAsync(Request("signa_register_students", registration));
        Assert.False(rejected.Success);
        Assert.DoesNotContain("doc-privado", rejected.Error!);
        Assert.Equal(service.McpRevision, fixture.Store.ReadMcpCourse(id).Revision);
        var valid = new[] { new { name = "Eva ficticia", document = "nuevo" } };
        var cutVersion = await Version(tools, course, 1);
        Assert.False((await tools.InvokeAsync(Request("signa_register_students",
            registration with { rosterVersion = cutVersion, students = valid }))).Success);
        await service.AddStudentAsync("Alta de escritorio");
        Assert.False((await tools.InvokeAsync(Request("signa_register_students", registration with { students = valid }))).Success);
        Assert.Equal(2, fixture.Store.ReadMcpCourse(id).Workspace.Students.Count);
    }

    [Fact]
    public async Task Creating_activities_rejects_invalid_weights_locked_or_configured_cuts_and_preserves_other_records()
    {
        using var fixture = new Fixture();
        var (id, service) = await fixture.CourseAsync();
        var student = Assert.Single(service.Current.Students);
        await service.SetGradeAsync(1, student.Id, "works", 4.5m);
        await service.AddWeekAsync(1, markAllPresent: true);
        await service.SetCutLockedAsync(3, true);
        var tools = new McpAcademicTools(fixture.Store);
        var course = await CourseRef(tools);
        var cutVersion = await Version(tools, course, 2);
        var plan = new { courseRef = course, cut = 2, cutVersion, activities = new object[] { new { name = "Parcial", weight = 90m } } };
        Assert.False((await tools.InvokeAsync(Request("signa_create_activities", plan))).Success);
        var partialWeights = new object[]
        {
            new { name = "Parcial", weight = 100m, subactivities = new object[] { new { name = "Teoría", weight = 100m }, new { name = "Práctica" } } }
        };
        Assert.False((await tools.InvokeAsync(Request("signa_create_activities", plan with { activities = partialWeights }))).Success);
        var valid = new object[] { new { name = "Parcial", weight = 100m } };
        Assert.False((await tools.InvokeAsync(Request("signa_create_activities", plan with { cut = 3, activities = valid }))).Success);
        var lockedVersion = await Version(tools, course, 3);
        Assert.False((await tools.InvokeAsync(Request("signa_create_activities", plan with { cut = 3, cutVersion = lockedVersion, activities = valid }))).Success);
        var configuredVersion = await Version(tools, course, 1);
        Assert.False((await tools.InvokeAsync(Request("signa_create_activities", plan with { cut = 1, cutVersion = configuredVersion, activities = valid }))).Success);
        Assert.Equal(service.McpRevision, fixture.Store.ReadMcpCourse(id).Revision);
        var accepted = await tools.InvokeAsync(Request("signa_create_activities", plan with { activities = valid }));
        Assert.True(accepted.Success, accepted.Error);
        var saved = fixture.Store.ReadMcpCourse(id).Workspace;
        Assert.Equal("works", Assert.Single(saved.Cuts[0].Groups).Id);
        Assert.Equal(4.5m, Assert.Single(saved.Cuts[0].Grades).Value);
        Assert.Equal(AttendanceState.Present, Assert.Single(saved.Cuts[0].Attendance).State);
        Assert.Equal("Parcial", Assert.Single(saved.Cuts[1].Groups).Name);
        Assert.Empty(saved.Cuts[2].Groups);
    }

    [Fact]
    public async Task Direct_tool_creates_course_and_writes_a_grade_without_a_desktop_session()
    {
        using var fixture = new Fixture();
        var (id, service) = await fixture.CourseAsync();
        var tools = new McpAcademicTools(fixture.Store);
        var semester = (await tools.InvokeAsync(Request(McpTools.Semesters, new { }))).Data.GetProperty("semesters")[0]
            .GetProperty("semesterRef").GetString()!;
        var course = (await tools.InvokeAsync(Request(McpTools.Courses, new { semesterRef = semester }))).Data
            .GetProperty("courses")[0].GetProperty("courseRef").GetString()!;
        var name = new { semesterRef = semester, code = "ps02", name = "Proceso ficticio", school = "Docencia", group = "G2" };
        Assert.Equal("created", (await tools.InvokeAsync(Request(McpTools.CreateCourse, name))).Data.GetProperty("state").GetString());
        Assert.Equal("already_exists", (await tools.InvokeAsync(Request(McpTools.CreateCourse, name))).Data.GetProperty("state").GetString());
        Assert.False((await tools.InvokeAsync(Request(McpTools.CreateCourse, name with { name = "Otra materia" }))).Success);
        var roster = (await tools.InvokeAsync(Request(McpTools.Roster, new McpRosterArgs(course)))).Data.GetProperty("students");
        Assert.DoesNotContain("doc-privado", roster.GetRawText());
        Assert.DoesNotContain("correo.test", roster.GetRawText());
        var student = roster[0].GetProperty("studentRef").GetString()!;
        var target = (await tools.InvokeAsync(Request(McpTools.Summary, new McpSummaryArgs(course, Cut: 1))))
            .Data.GetProperty("targets")[0].GetProperty("targetRef").GetString()!;
        var batch = new McpPrepareArgs(course, target, Guid.NewGuid(), [new(student, 0)]);
        var prepared = await tools.InvokeAsync(Request(McpTools.Prepare, batch));
        Assert.True(prepared.Success, prepared.Error);
        Assert.Equal(service.McpRevision, fixture.Store.ReadMcpCourse(id).Revision);
        var operation = prepared.Data.GetProperty("operationId").GetGuid();
        var applied = await tools.InvokeAsync(Request(McpTools.Apply, new { operationId = operation }));
        Assert.True(applied.Success, applied.Error);
        Assert.Equal("applied", applied.Data.GetProperty("state").GetString());
        var grade = Assert.Single(fixture.Store.ReadMcpCourse(id).Workspace.Cuts[0].Grades);
        Assert.Equal(0, grade.Value);
        var reopened = new McpAcademicTools(fixture.Store);
        Assert.Equal("applied", (await reopened.InvokeAsync(Request(McpTools.Apply, new { operationId = operation })))
            .Data.GetProperty("state").GetString());
        Assert.Equal(service.McpRevision + 1, fixture.Store.ReadMcpCourse(id).Revision);
    }

    [Fact]
    public void Profile_operation_lease_blocks_cleanup_without_touching_the_catalog()
    {
        using var fixture = new Fixture();
        var semester = new CatalogService(fixture.Store).CreateSemester(2026, 2);
        using (SignaLocalProfile.AcquireOperation(fixture.Database))
        {
            Assert.Throws<AcademicValidationException>(() => new SqliteLocalDataResetService(fixture.Database, () => false).Reset(true));
            Assert.Equal(semester, Assert.Single(fixture.Store.Semesters()));
        }
        _ = new SqliteLocalDataResetService(fixture.Database, () => false).Reset(true);
        Assert.Empty(fixture.Store.Semesters());
    }

    [Fact]
    public async Task Grade_overwrites_require_intent_and_late_changes_invalidate_previews()
    {
        using var fixture = new Fixture();
        var (id, service) = await fixture.CourseAsync();
        var studentId = Assert.Single(service.Current.Students).Id;
        await service.SetGradeAsync(1, studentId, "works", 1m);
        var tools = new McpAcademicTools(fixture.Store);
        var course = await CourseRef(tools);
        var roster = (await tools.InvokeAsync(Request(McpTools.Roster, new McpRosterArgs(course)))).Data.GetProperty("students");
        var student = roster[0].GetProperty("studentRef").GetString()!;
        var target = (await tools.InvokeAsync(Request(McpTools.Summary, new McpSummaryArgs(course, Cut: 1))))
            .Data.GetProperty("targets")[0].GetProperty("targetRef").GetString()!;
        var batch = new McpPrepareArgs(course, target, Guid.NewGuid(), [new(student, 0)]);
        Assert.False((await tools.InvokeAsync(Request(McpTools.Prepare, new
        {
            courseRef = course, targetRef = target, requestId = batch.RequestId, grades = new[] { new { studentRef = student, grade = "0" } }
        }))).Success);
        Assert.False((await tools.InvokeAsync(Request(McpTools.Prepare, new
        {
            courseRef = course, targetRef = target, requestId = batch.RequestId,
            grades = new[] { new { studentRef = student, grade = 0, databasePath = "ignored" } }
        }))).Success);
        Assert.True((await tools.InvokeAsync(Request(McpTools.Prepare, batch))).Success);
        Assert.False((await tools.InvokeAsync(Request(McpTools.Prepare, batch with { Grades = [new(student, 5m)] }))).Success);
        Assert.False((await tools.InvokeAsync(Request(McpTools.Apply, new McpApplyArgs(batch.RequestId)))).Success);
        Assert.Equal(1m, Assert.Single(fixture.Store.ReadMcpCourse(id).Workspace.Cuts[0].Grades).Value);
        await service.SetCutLockedAsync(1, true);
        Assert.False((await tools.InvokeAsync(Request(McpTools.Apply, new McpApplyArgs(batch.RequestId, true)))).Success);
        Assert.Equal(1m, Assert.Single(fixture.Store.ReadMcpCourse(id).Workspace.Cuts[0].Grades).Value);
        Assert.Null(fixture.Store.FindMcpReceipt(batch.RequestId));
    }

    [Fact]
    public async Task Sqlite_receipt_and_lot_rollback_together_and_survive_backup()
    {
        using var fixture = new Fixture();
        var (id, service) = await fixture.CourseAsync();
        var student = Assert.Single(service.Current.Students);
        var proposal = new McpGradeProposal(Guid.NewGuid(), id, 1, "works", service.McpRevision!.Value,
            DateTimeOffset.UtcNow.AddMinutes(1), [new(student.Id, null, 3.5m)]);
        await service.ApplyMcpGradesAsync(proposal);
        var first = Assert.IsType<McpGradeReceipt>(fixture.Store.FindMcpReceipt(proposal.Id));
        await Assert.ThrowsAsync<SqliteException>(() => service.ApplyMcpGradesAsync(proposal with
        {
            Revision = service.McpRevision!.Value, Rows = [new(student.Id, 3.5m, 0)]
        }));
        Assert.Equal(first.AppliedRevision, fixture.Store.ReadMcpCourse(id).Revision);
        Assert.Equal(3.5m, Assert.Single(fixture.Store.ReadMcpCourse(id).Workspace.Cuts[0].Grades).Value);

        var backup = new LocalBackupService(fixture.Database);
        var copy = Path.Combine(fixture.DirectoryPath, "ficticio.aulabak");
        backup.Create(copy);
        Assert.Equal(1, backup.Inspect(copy).CourseCount);
        await service.RevertMcpGradesAsync(first, DateTimeOffset.UtcNow);
        Assert.Empty(fixture.Store.ReadMcpCourse(id).Workspace.Cuts[0].Grades);
        Assert.True(fixture.Store.FindMcpReceipt(proposal.Id)?.Reverted);
        _ = new SqliteLocalDataResetService(fixture.Database, () => false).Reset(true);
        Assert.Empty(fixture.Store.Semesters());
        Assert.True(File.Exists(copy));
    }

    private static async Task<string> CourseRef(McpAcademicTools tools)
    {
        var semester = (await tools.InvokeAsync(Request(McpTools.Semesters, new { }))).Data.GetProperty("semesters")[0]
            .GetProperty("semesterRef").GetString();
        return (await tools.InvokeAsync(Request(McpTools.Courses, new { semesterRef = semester }))).Data.GetProperty("courses")[0]
            .GetProperty("courseRef").GetString()!;
    }

    private static McpWireRequest Request<T>(string tool, T args) =>
        new(tool, JsonSerializer.SerializeToElement(args, McpWire.Json));

    private static async Task<string> Version(McpAcademicTools tools, string course, int? cut = null)
    {
        var reply = await tools.InvokeAsync(cut is int number
            ? Request(McpTools.Summary, new McpSummaryArgs(course, Cut: number))
            : Request(McpTools.Roster, new McpRosterArgs(course)));
        Assert.True(reply.Success, reply.Error);
        return reply.Data.GetProperty(cut is null ? "rosterVersion" : "cutVersion").GetString()!;
    }

    private sealed class Fixture : IDisposable
    {
        public string DirectoryPath { get; } = Path.Combine(Path.GetTempPath(), "signa-mcp-test-" + Guid.NewGuid().ToString("N"));
        public string Database => Path.Combine(DirectoryPath, "ficticio.db");
        public SqliteCatalogStore Store { get; }
        public Fixture() => Store = new(Database);
        public async Task<(string Id, WorkspaceService Service)> CourseAsync()
        {
            var catalog = new CatalogService(Store);
            var semester = catalog.CreateSemester(2026, 2);
            var course = catalog.CreateCourse(semester.Id, "EX01", "Curso ficticio", "Docencia", "G1");
            var service = catalog.Open(course.Id);
            await service.ConfigureGroupsAsync(1, [new() { Id = "works", Name = "Taller ficticio", Weight = 100 }]);
            await service.AddStudentAsync("Ana ficticia", "doc-privado", "ana@correo.test", "3000000000");
            return (course.Id, service);
        }
        public void Dispose() => Directory.Delete(DirectoryPath, recursive: true);
    }
}
