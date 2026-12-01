using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GestorDocente.Domain;
using Signa.Mcp;

namespace GestorDocente.Application.Mcp;

public sealed record McpOperationStatus(Guid OperationId, string State, int Rows, int Overwrites);

/// <summary>Autorización de una sesión para una materia. Solo crea borradores, nunca guarda.</summary>
public sealed class McpAcademicSession(string courseId, bool allowNames, bool allowImport,
    Func<string, McpCourseSnapshot> readCourse, TimeProvider? clock = null)
{
    private const int PageSize = 50;
    private readonly byte[] aliases = RandomNumberGenerator.GetBytes(32);
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly object gate = new();
    private readonly Dictionary<Guid, Operation> requests = [];
    private McpGradeProposal? pending;
    private bool revoked;

    private sealed record Operation(byte[] Fingerprint, McpOperationStatus Status);

    public McpGradeProposal? Pending
    {
        get { lock (gate) { Expire(); return revoked ? null : pending; } }
    }

    public void Revoke()
    {
        lock (gate)
        {
            revoked = true;
            if (pending is not null) SetState(pending.Id, "rejected");
            pending = null;
        }
    }

    public bool TakeForReview(Guid id, bool approved)
    {
        lock (gate)
        {
            Expire();
            if (revoked || pending?.Id != id) return false;
            pending = null;
            SetState(id, approved ? "applying" : "rejected");
            return true;
        }
    }

    public void Complete(Guid id, string state)
    {
        if (state is not ("applied" or "applied_refresh_required" or "stale" or "failed" or "reverted"))
            throw new ArgumentOutOfRangeException(nameof(state));
        lock (gate) SetState(id, state);
    }

    public McpWireReply Invoke(McpWireRequest request)
    {
        if (request.Version != McpWire.Version || request.Arguments.ValueKind != JsonValueKind.Object)
            return McpWireReply.Fail("Solicitud MCP incompatible.");
        lock (gate) { if (revoked) return McpWireReply.Fail("Sesión desconectada."); }
        try
        {
            var result = request.Tool switch
            {
                McpTools.Semesters => Semesters(Parse<McpNoArguments>(request)),
                McpTools.Courses => Courses(Parse<McpCoursesArgs>(request)),
                McpTools.Summary => Summary(Parse<McpSummaryArgs>(request)),
                McpTools.Roster when allowNames => Roster(Parse<McpRosterArgs>(request)),
                McpTools.Prepare when allowImport && allowNames => Prepare(Parse<McpPrepareArgs>(request)),
                McpTools.Status when allowImport => Status(Parse<McpStatusArgs>(request)),
                _ => McpWireReply.Fail("Operación no autorizada para esta sesión.")
            };
            lock (gate) return revoked ? McpWireReply.Fail("Sesión desconectada.") : result;
        }
        catch (JsonException) { return McpWireReply.Fail("Los argumentos no coinciden con el esquema de la herramienta."); }
        catch (AcademicValidationException ex) { return McpWireReply.Fail(ex.Message); }
    }

    private McpWireReply Semesters(McpNoArguments args)
    {
        var workspace = readCourse(courseId).Workspace;
        return McpWireReply.Ok(new { semesters = new[] { new { semesterRef = SemesterRef(workspace), name = workspace.Period } } });
    }

    private McpWireReply Courses(McpCoursesArgs args)
    {
        var workspace = readCourse(courseId).Workspace;
        if (args.SemesterRef != SemesterRef(workspace)) return Denied();
        return McpWireReply.Ok(new { courses = new[] { Course(workspace) } });
    }

    private McpWireReply Summary(McpSummaryArgs args)
    {
        if (args.CourseRef != CourseRef || args.Offset < 0) return Denied();
        var snapshot = readCourse(courseId);
        var workspace = snapshot.Workspace;
        if (args.Cut is int number)
        {
            var cut = workspace.Cuts.SingleOrDefault(item => item.Number == number);
            if (cut is null) return Denied();
            var targets = EditableTargets(cut).Skip(args.Offset).Take(PageSize + 1).ToArray();
            return McpWireReply.Ok(new
            {
                course = Course(workspace), cut = cut.Number, label = Label(cut.Label), cut.IsLocked,
                nextOffset = NextOffset(args.Offset, targets.Length),
                targets = targets.Take(PageSize).Select(t => new
                {
                    targetRef = TargetRef(snapshot.Revision, number, t.Id), t.Name, t.Weight, t.Group, t.Weighted
                }).ToArray()
            });
        }
        var results = AcademicPerformanceProjection.Build(workspace).Cuts.ToDictionary(cut => cut.Number);
        var cuts = workspace.Cuts.OrderBy(cut => cut.Number).Skip(args.Offset).Take(PageSize + 1).ToArray();
        return McpWireReply.Ok(new
        {
            course = Course(workspace), workspace.CutWeightsPending, nextOffset = NextOffset(args.Offset, cuts.Length),
            cuts = cuts.Take(PageSize).Select(cut => new
            {
                cut.Number, label = Label(cut.Label), cut.Weight, cut.IsLocked, performance = results[cut.Number]
            }).ToArray()
        });
    }

    private McpWireReply Roster(McpRosterArgs args)
    {
        if (args.CourseRef != CourseRef || args.Offset < 0) return Denied();
        var students = readCourse(courseId).Workspace.Students
            .OrderBy(student => student.FullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(student => student.Id, StringComparer.Ordinal)
            .Skip(args.Offset).Take(PageSize + 1).ToArray();
        return McpWireReply.Ok(new
        {
            nextOffset = NextOffset(args.Offset, students.Length),
            students = students.Take(PageSize).Select(student => new
            {
                studentRef = Alias("student", student.Id), name = Label(student.FullName)
            }).ToArray()
        });
    }

    private McpWireReply Prepare(McpPrepareArgs args)
    {
        if (args.CourseRef != CourseRef) return Denied();
        if (args.RequestId == Guid.Empty || args.Grades is null || args.Grades.Length is < 1 or > 5000 ||
            args.Grades.Any(row => row is null || row.StudentRef is not { Length: 32 } || row.Grade is < 0 or > 5) ||
            args.Grades.Select(row => row.StudentRef).Distinct(StringComparer.Ordinal).Count() != args.Grades.Length)
            return McpWireReply.Fail("Envía entre 1 y 5000 estudiantes únicos con notas decimales de 0 a 5 y un identificador de solicitud.");

        var fingerprint = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(args with
        {
            Grades = args.Grades.OrderBy(row => row.StudentRef, StringComparer.Ordinal)
                .Select(row => row with { Grade = decimal.Parse(row.Grade.ToString("G29", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture) })
                .ToArray()
        }, McpWire.Json));

        lock (gate)
        {
            Expire();
            if (requests.TryGetValue(args.RequestId, out var previous)) return Repeat(previous, fingerprint);
            if (revoked || pending is not null || requests.Count >= 64 || requests.Values.Any(item => item.Status.State == "applying"))
                return McpWireReply.Fail("La sesión no admite más propuestas ahora. Revisa el lote pendiente en SIGNA.");
        }

        var snapshot = readCourse(courseId);
        if (!snapshot.CurrentSchema) return McpWireReply.Fail("Abre y actualiza la materia en SIGNA antes de preparar notas.");
        var workspace = snapshot.Workspace;
        var target = workspace.Cuts.SelectMany(cut => EditableTargets(cut).Select(item => (Cut: cut, item.Id)))
            .FirstOrDefault(item => TargetRef(snapshot.Revision, item.Cut.Number, item.Id) == args.TargetRef);
        if (target.Cut is null) return McpWireReply.Fail("El destino ya no es válido. Consulta de nuevo las actividades del corte.");
        if (target.Cut.IsLocked) return McpWireReply.Fail("El corte está bloqueado.");
        var students = workspace.Students.ToDictionary(student => Alias("student", student.Id), StringComparer.Ordinal);
        if (args.Grades.Any(row => !students.ContainsKey(row.StudentRef))) return Denied();
        var grades = new AcademicCutReadIndex(target.Cut);
        var rows = args.Grades.Select(row =>
        {
            var student = students[row.StudentRef];
            return new McpReviewRow(student.Id, student.FullName, grades.Grade(student.Id, target.Id), row.Grade);
        }).Where(row => row.Before != row.After).ToArray();
        var id = Guid.NewGuid();
        var status = new McpOperationStatus(id, rows.Length == 0 ? "no_changes" : "pending", rows.Length,
            rows.Count(row => row.Before is not null));
        lock (gate)
        {
            if (requests.TryGetValue(args.RequestId, out var previous)) return Repeat(previous, fingerprint);
            if (revoked || pending is not null || requests.Count >= 64 || requests.Values.Any(item => item.Status.State == "applying"))
                return McpWireReply.Fail("Ya hay una solicitud activa. Revisa el estado en SIGNA.");
            requests.Add(args.RequestId, new(fingerprint, status));
            if (rows.Length != 0)
                pending = new(id, courseId, target.Cut.Number, target.Id, snapshot.Revision, time.GetUtcNow().AddMinutes(10),
                    Array.AsReadOnly(rows));
            return McpWireReply.Ok(status);
        }
    }

    private McpWireReply Status(McpStatusArgs args)
    {
        lock (gate)
        {
            Expire();
            var operation = requests.Values.SingleOrDefault(item => item.Status.OperationId == args.OperationId);
            return operation is null ? Denied() : McpWireReply.Ok(operation.Status);
        }
    }

    private void Expire()
    {
        if (pending is not {} proposal || proposal.ExpiresAt > time.GetUtcNow()) return;
        SetState(proposal.Id, "expired");
        pending = null;
    }

    private void SetState(Guid id, string state)
    {
        var entry = requests.FirstOrDefault(pair => pair.Value.Status.OperationId == id);
        if (entry.Value is { } operation)
            requests[entry.Key] = operation with { Status = operation.Status with { State = state } };
    }

    private static McpWireReply Repeat(Operation previous, byte[] fingerprint) =>
        CryptographicOperations.FixedTimeEquals(previous.Fingerprint, fingerprint)
            ? McpWireReply.Ok(previous.Status)
            : McpWireReply.Fail("Ese identificador ya corresponde a un lote distinto.");

    private static McpWireReply Denied() => McpWireReply.Fail("Referencia fuera del alcance de la sesión.");
    private static T Parse<T>(McpWireRequest request) =>
        request.Arguments.Deserialize<T>(McpWire.Json) ?? throw new JsonException();
    private static int? NextOffset(int offset, int count) => count > PageSize ? offset + PageSize : null;
    private string CourseRef => Alias("course", courseId);
    private string SemesterRef(AcademicWorkspace workspace) => Alias("semester", workspace.SemesterId);
    private string TargetRef(long revision, int cut, string id) =>
        Alias("target", FormattableString.Invariant($"{revision}:{cut}:{id}"));
    private string Alias(string kind, string id) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(aliases, Encoding.UTF8.GetBytes(kind + ":" + id)).AsSpan(0, 16));
    private object Course(AcademicWorkspace workspace) => new
    {
        courseRef = CourseRef, name = Label(workspace.CourseName), code = Label(workspace.CourseCode),
        group = Label(workspace.GroupName), period = workspace.Period, studentCount = workspace.Students.Count
    };
    private static string Label(string text) => new(text.Take(256).Select(c =>
        char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format ? ' ' : c).ToArray());
    private static IEnumerable<(string Id, string Name, decimal? Weight, string? Group, bool Weighted)> EditableTargets(AcademicCut cut) =>
        cut.Groups.SelectMany(group => group.Mode == EvaluationMode.Direct
            ? [(group.Id, Label(group.Name), (decimal?)group.Weight, (string?)null, false)]
            : group.Activities.Select(activity =>
                (activity.Id, Label(activity.Name), activity.Weight, (string?)Label(group.Name), group.UseWeightedAverage)));
}
