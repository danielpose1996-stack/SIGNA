using System.Text.Json;
using System.Runtime.Versioning;
using GestorDocente.Application;
using GestorDocente.Application.Mcp;
using GestorDocente.Domain;
using GestorDocente.Infrastructure;
using Microsoft.Data.Sqlite;
using Signa.Mcp;
using Xunit;

namespace GestorDocente.Infrastructure.Tests;

public sealed class McpIntegrationTests
{
    [Fact]
    public async Task Windows_pairing_connects_once_and_exchanges_only_framed_data()
    {
        if (OperatingSystem.IsWindows()) await VerifyWindowsPairingAsync();
    }

    [SupportedOSPlatform("windows")]
    private static async Task VerifyWindowsPairingAsync()
    {
        using var fixture = new Fixture();
        var links = Path.Combine(fixture.DirectoryPath, "ipc");
        using var channel = WindowsMcpChannel.Open(links);
        Assert.Throws<IOException>(() => WindowsMcpChannel.Open(links));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var accept = channel.AcceptAsync(deadline.Token);
        using var client = await WindowsMcpChannel.ConnectAsync(deadline.Token, links);
        await accept;
        Assert.False(File.Exists(Path.Combine(links, "pair.json")));
        await Assert.ThrowsAsync<FileNotFoundException>(async () =>
        {
            using var another = await WindowsMcpChannel.ConnectAsync(deadline.Token, links);
        });

        await McpWire.WriteAsync(client, Request(McpTools.Semesters, new { }), deadline.Token);
        var request = await McpWire.ReadAsync<McpWireRequest>(channel.Server, deadline.Token);
        Assert.Equal(McpTools.Semesters, request.Tool);
        await McpWire.WriteAsync(channel.Server, McpWireReply.Ok(new { count = 1 }), deadline.Token);
        Assert.Equal(1, (await McpWire.ReadAsync<McpWireReply>(client, deadline.Token)).Data.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Read_permissions_and_strict_proposals_keep_identification_and_writes_local()
    {
        using var fixture = new Fixture();
        var (id, service) = await fixture.CourseAsync();
        var initial = service.McpRevision;
        var scoped = new McpAcademicSession(id, false, false, fixture.Store.ReadMcpCourse);
        var scopedCourse = CourseRef(scoped);
        Assert.False(scoped.Invoke(Request(McpTools.Roster, new McpRosterArgs(scopedCourse))).Success);
        Assert.False(scoped.Invoke(Request(McpTools.Summary, new McpSummaryArgs(new string('0', 32)))).Success);
        Assert.False(scoped.Invoke(Request("signa_apply_grades", new { })).Success);
        Assert.False(scoped.Invoke(Request(McpTools.Status, new McpStatusArgs(Guid.NewGuid()))).Success);
        Assert.DoesNotContain("Ana ficticia", scoped.Invoke(Request(McpTools.Summary, new McpSummaryArgs(scopedCourse))).Data.GetRawText());

        var session = new McpAcademicSession(id, true, true, fixture.Store.ReadMcpCourse);
        var course = CourseRef(session);
        Assert.NotEqual(scopedCourse, course);
        var roster = session.Invoke(Request(McpTools.Roster, new McpRosterArgs(course))).Data.GetProperty("students");
        Assert.DoesNotContain("doc-privado", roster.GetRawText());
        Assert.DoesNotContain("correo.test", roster.GetRawText());
        var student = roster[0].GetProperty("studentRef").GetString()!;
        var target = session.Invoke(Request(McpTools.Summary, new McpSummaryArgs(course, Cut: 1)))
            .Data.GetProperty("targets")[0].GetProperty("targetRef").GetString()!;
        var batch = new McpPrepareArgs(course, target, Guid.NewGuid(), [new(student, 0)]);
        Assert.False(session.Invoke(Request(McpTools.Prepare, new
        {
            courseRef = course, targetRef = target, requestId = batch.RequestId, grades = new[] { new { studentRef = student, grade = "0" } }
        })).Success);
        Assert.False(session.Invoke(Request(McpTools.Prepare, new
        {
            courseRef = course, targetRef = target, requestId = batch.RequestId,
            grades = new[] { new { studentRef = student, grade = 0, approved = true } }
        })).Success);

        var reply = session.Invoke(Request(McpTools.Prepare, batch));
        Assert.True(reply.Success, reply.Error);
        var operation = reply.Data.GetProperty("operationId").GetGuid();
        Assert.Equal("pending", reply.Data.GetProperty("state").GetString());
        Assert.Equal(operation, session.Invoke(Request(McpTools.Prepare, batch)).Data.GetProperty("operationId").GetGuid());
        Assert.False(session.Invoke(Request(McpTools.Prepare, batch with { Grades = [new(student, 4)] })).Success);
        Assert.Equal(initial, fixture.Store.ReadMcpCourse(id).Revision);
        Assert.Empty(fixture.Store.RecentMcpReceipts(id, DateTimeOffset.UtcNow));
        var proposal = Assert.IsType<McpGradeProposal>(session.Pending);
        Assert.True(session.TakeForReview(operation, true));
        Assert.False(session.TakeForReview(operation, true));
        await service.ApplyMcpGradesAsync(proposal);
        session.Complete(operation, "applied");
        Assert.Equal("applied", session.Invoke(Request(McpTools.Prepare, batch)).Data.GetProperty("state").GetString());
        var receipt = Assert.Single(fixture.Store.RecentMcpReceipts(id, DateTimeOffset.UtcNow));
        Assert.Equal(0m, Assert.Single(receipt.Changes).After);

        session.Revoke();
        Assert.False(session.Invoke(Request(McpTools.Roster, new McpRosterArgs(course))).Success);
    }

    [Fact]
    public async Task Sqlite_receipt_and_lot_rollback_together_and_survive_backup()
    {
        using var fixture = new Fixture();
        var (id, service) = await fixture.CourseAsync();
        var student = Assert.Single(service.Current.Students);
        var proposal = new McpGradeProposal(Guid.NewGuid(), id, 1, "works", service.McpRevision!.Value,
            DateTimeOffset.UtcNow.AddMinutes(1), [new(student.Id, student.FullName, null, 3.5m)]);
        await service.ApplyMcpGradesAsync(proposal);
        var first = Assert.Single(fixture.Store.RecentMcpReceipts(id, DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<SqliteException>(() => service.ApplyMcpGradesAsync(proposal with
        {
            Revision = service.McpRevision!.Value, Rows = [new(student.Id, student.FullName, 3.5m, 0)]
        }));
        Assert.Equal(first.AppliedRevision, fixture.Store.ReadMcpCourse(id).Revision);
        Assert.Equal(3.5m, Assert.Single(fixture.Store.ReadMcpCourse(id).Workspace.Cuts[0].Grades).Value);

        var backup = new LocalBackupService(fixture.Database);
        var copy = Path.Combine(fixture.DirectoryPath, "ficticio.aulabak");
        backup.Create(copy);
        Assert.Equal(1, backup.Inspect(copy).CourseCount);
        await service.RevertMcpGradesAsync(first, DateTimeOffset.UtcNow);
        Assert.Empty(fixture.Store.ReadMcpCourse(id).Workspace.Cuts[0].Grades);
        Assert.True(Assert.Single(fixture.Store.RecentMcpReceipts(id, DateTimeOffset.UtcNow)).Reverted);
        _ = new SqliteLocalDataResetService(fixture.Database, () => false).Reset(true);
        Assert.Empty(fixture.Store.Semesters());
        Assert.True(File.Exists(copy));
    }

    private static string CourseRef(McpAcademicSession session)
    {
        var semester = session.Invoke(Request(McpTools.Semesters, new { })).Data.GetProperty("semesters")[0]
            .GetProperty("semesterRef").GetString();
        return session.Invoke(Request(McpTools.Courses, new { semesterRef = semester })).Data.GetProperty("courses")[0]
            .GetProperty("courseRef").GetString()!;
    }

    private static McpWireRequest Request<T>(string tool, T args) =>
        new(McpWire.Version, tool, JsonSerializer.SerializeToElement(args, McpWire.Json));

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
