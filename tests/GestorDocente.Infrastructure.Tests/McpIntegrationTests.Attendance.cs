using GestorDocente.Application;
using GestorDocente.Application.Mcp;
using GestorDocente.Domain;
using Microsoft.Data.Sqlite;
using Signa.Mcp;
using Xunit;

namespace GestorDocente.Infrastructure.Tests;

public sealed partial class McpIntegrationTests
{
    [Fact]
    public async Task Attendance_creates_a_week_with_exceptions_and_preserves_the_percentage_rules()
    {
        using var fixture = new Fixture();
        var (id, service) = await fixture.CourseAsync();
        await service.AddStudentAsync("Bruno ficticio");
        await service.AddStudentAsync("Carla ficticia");
        await service.AddStudentAsync("Diego ficticio");
        var tools = new McpAcademicTools(fixture.Store);
        var course = await CourseRef(tools);
        var before = (await Attendance(tools, course)).Data;
        Assert.Empty(before.GetProperty("weeks").EnumerateArray());
        var rows = before.GetProperty("students");
        var revision = fixture.Store.ReadMcpCourse(id).Revision;
        var saved = await tools.InvokeAsync(Request("signa_create_attendance_week", new
        {
            courseRef = course, cut = 1, cutVersion = before.GetProperty("cutVersion").GetString(),
            kind = "activities", date = "2026-11-19", markAllPresent = true,
            records = new[]
            {
                new { studentRef = rows[1].GetProperty("studentRef").GetString(), state = "A" },
                new { studentRef = rows[2].GetProperty("studentRef").GetString(), state = "T" },
                new { studentRef = rows[3].GetProperty("studentRef").GetString(), state = "J" }
            }
        }));
        Assert.True(saved.Success, saved.Error);
        var persisted = fixture.Store.ReadMcpCourse(id);
        Assert.Equal(revision + 1, persisted.Revision);
        var week = Assert.Single(persisted.Workspace.Cuts[0].Weeks);
        Assert.Equal(new DateOnly(2026, 11, 19), week.Date);
        Assert.Equal(WeekKind.Activities, week.Kind);
        Assert.Empty(persisted.Workspace.Cuts[1].Weeks);
        var current = (await Attendance(tools, course)).Data;
        Assert.DoesNotContain("doc-privado", current.GetRawText());
        Assert.DoesNotContain("ana@correo.test", current.GetRawText());
        Assert.Equal(200m / 3m, current.GetProperty("group").GetProperty("percentage").GetDecimal());
        Assert.Equal("P", current.GetProperty("students")[0].GetProperty("records")[0].GetProperty("state").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, current.GetProperty("students")[3].GetProperty("summary").GetProperty("percentage").ValueKind);
    }

    [Fact]
    public async Task Attendance_rejects_invalid_stale_and_locked_writes_and_requires_overwrite_confirmation()
    {
        using var fixture = new Fixture();
        var (id, service) = await fixture.CourseAsync();
        await service.AddStudentAsync("Bruno ficticio");
        await service.AddWeekAsync(1);
        await service.SetAttendanceAsync(1, service.Current.Students[0].Id, 1, AttendanceState.Present);
        var tools = new McpAcademicTools(fixture.Store);
        var course = await CourseRef(tools);
        var current = (await Attendance(tools, course)).Data;
        var week = current.GetProperty("weeks")[0].GetProperty("weekRef").GetString();
        var version = current.GetProperty("cutVersion").GetString();
        var students = current.GetProperty("students");
        var ana = students[0].GetProperty("studentRef").GetString();
        var bruno = students[1].GetProperty("studentRef").GetString();
        var before = fixture.Store.ReadMcpCourse(id).Revision;

        Task<McpWireReply> Write(string? first, string? second, string? secondState, bool overwrite = false, string? confirmationRef = null) =>
            tools.InvokeAsync(Request("signa_record_attendance", new
            {
                courseRef = course, cut = 1, cutVersion = version, weekRef = week, overwriteExisting = overwrite, confirmationRef,
                records = new[] { new { studentRef = first, state = (string?)null }, new { studentRef = second, state = secondState } }
            }));

        Assert.False((await Write(ana, ana, "T", true)).Success);
        Assert.False((await Write(ana, bruno, "X", true)).Success);
        Assert.False((await Write(ana, new string('0', 32), "T", true)).Success);
        var confirmation = await Write(ana, bruno, "T");
        Assert.True(confirmation.Success, confirmation.Error);
        Assert.Equal("confirmation_required", confirmation.Data.GetProperty("state").GetString());
        var permit = confirmation.Data.GetProperty("confirmationRef").GetString();
        Assert.Equal("confirmation_required", (await Write(ana, bruno, "T", true)).Data.GetProperty("state").GetString());
        Assert.Equal("confirmation_required", (await Write(ana, bruno, "J", true, permit)).Data.GetProperty("state").GetString());
        Assert.Equal(before, fixture.Store.ReadMcpCourse(id).Revision);
        var valid = await Write(ana, bruno, "T", true, permit);
        Assert.True(valid.Success, valid.Error);
        var persisted = fixture.Store.ReadMcpCourse(id);
        Assert.Equal(before + 1, persisted.Revision);
        Assert.Equal(AttendanceState.Late, Assert.Single(persisted.Workspace.Cuts[0].Attendance).State);
        Assert.False((await Write(ana, bruno, "T", true)).Success);

        await new CatalogService(fixture.Store).Open(id).SetCutLockedAsync(1, true);
        current = (await Attendance(tools, course)).Data;
        version = current.GetProperty("cutVersion").GetString();
        Assert.True(current.GetProperty("isLocked").GetBoolean());
        Assert.False((await Write(ana, bruno, "A", true)).Success);
    }

    [Fact]
    public async Task Attendance_week_lifecycle_and_grade_configuration_keep_records_and_count_active_absences()
    {
        using var fixture = new Fixture();
        var (id, service) = await fixture.CourseAsync();
        await service.AddWeekAsync(1, date: new DateOnly(2026, 11, 19));
        await service.AddWeekAsync(1);
        await service.SetAttendanceAsync(1, service.Current.Students[0].Id, 1, AttendanceState.Absent);
        await service.SetAttendanceAsync(1, service.Current.Students[0].Id, 2, AttendanceState.Justified);
        var tools = new McpAcademicTools(fixture.Store);
        var course = await CourseRef(tools);
        var current = (await Attendance(tools, course)).Data;
        var week = current.GetProperty("weeks")[0].GetProperty("weekRef").GetString();
        var changed = await tools.InvokeAsync(Request("signa_update_attendance_week", new
        {
            courseRef = course, cut = 1, cutVersion = current.GetProperty("cutVersion").GetString(), weekRef = week,
            kind = "activities", date = (string?)null
        }));
        Assert.True(changed.Success, changed.Error);
        Assert.Null(fixture.Store.ReadMcpCourse(id).Workspace.Cuts[0].Weeks[0].Date);
        Assert.False((await SetStatus("retire")).Success);
        Assert.True((await SetStatus("retire", confirmed: true)).Success);
        Assert.Equal(0, await Absences());
        current = (await Attendance(tools, course)).Data;
        Assert.Equal(1, current.GetProperty("weeks")[0].GetProperty("number").GetInt32());
        Assert.Single(current.GetProperty("retiredWeeks").EnumerateArray());
        Assert.True((await SetStatus("restore")).Success);
        Assert.Equal(1, await Absences());

        current = (await Attendance(tools, course)).Data;
        var configured = await tools.InvokeAsync(Request("signa_configure_attendance_grading", new
        {
            courseRef = course, cut = 1, cutVersion = current.GetProperty("cutVersion").GetString(), enabled = true,
            present = 5, absent = 0, justified = 4, late = 2
        }));
        Assert.True(configured.Success, configured.Error);
        current = (await Attendance(tools, course)).Data;
        Assert.Equal(2m, current.GetProperty("students")[0].GetProperty("attendanceGrade").GetDecimal());
        var disabled = await tools.InvokeAsync(Request("signa_configure_attendance_grading", new
        {
            courseRef = course, cut = 1, cutVersion = current.GetProperty("cutVersion").GetString(), enabled = false
        }));
        Assert.True(disabled.Success, disabled.Error);
        var stored = fixture.Store.ReadMcpCourse(id).Workspace.Cuts[0];
        Assert.Equal(new AttendanceGradePolicy(false, 5, 0, 4, 2), stored.AttendanceGrading);
        Assert.Empty(stored.Grades);

        async Task<McpWireReply> SetStatus(string action, bool confirmed = false)
        {
            var data = (await Attendance(tools, course)).Data;
            return await tools.InvokeAsync(Request("signa_set_attendance_week_status", new
            {
                courseRef = course, cut = 1, cutVersion = data.GetProperty("cutVersion").GetString(), weekRef = week, action, confirmed
            }));
        }

        async Task<int> Absences()
        {
            var reply = await tools.InvokeAsync(Request("signa_get_attendance_consolidated", new { courseRef = course }));
            Assert.True(reply.Success, reply.Error);
            return reply.Data.GetProperty("students")[0].GetProperty("totalAbsences").GetInt32();
        }
    }

    [Fact]
    public async Task Failure_to_commit_a_week_with_attendance_leaves_the_cut_unchanged()
    {
        using var fixture = new Fixture();
        var (id, _) = await fixture.CourseAsync();
        var tools = new McpAcademicTools(fixture.Store);
        var course = await CourseRef(tools);
        var version = await Version(tools, course, 1);
        var revision = fixture.Store.ReadMcpCourse(id).Revision;
        using (var db = new SqliteConnection($"Data Source={fixture.Database};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "CREATE TRIGGER reject_week BEFORE UPDATE ON course_workspaces BEGIN SELECT RAISE(ABORT,'fallo simulado'); END";
            command.ExecuteNonQuery();
        }
        await Assert.ThrowsAsync<SqliteException>(() => tools.InvokeAsync(Request("signa_create_attendance_week", new
        {
            courseRef = course, cut = 1, cutVersion = version, markAllPresent = true
        })));
        var after = fixture.Store.ReadMcpCourse(id);
        Assert.Equal(revision, after.Revision);
        Assert.Empty(after.Workspace.Cuts[0].Weeks);
        Assert.Empty(after.Workspace.Cuts[0].Attendance);
    }

    private static async Task<McpWireReply> Attendance(McpAcademicTools tools, string course)
    {
        var reply = await tools.InvokeAsync(Request("signa_get_attendance", new { courseRef = course, cut = 1 }));
        Assert.True(reply.Success, reply.Error);
        return reply;
    }
}
