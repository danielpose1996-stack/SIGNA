using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GestorDocente.Domain;
using Signa.Mcp;

namespace GestorDocente.Application.Mcp;

/// <summary>Fixed academic tools for a local MCP process. Calls are serialized by the host.</summary>
public sealed partial class McpAcademicTools(IMcpCatalogStore store)
{
    private const int PageSize = 50;
    private readonly byte[] references = RandomNumberGenerator.GetBytes(32);
    private readonly Dictionary<string, string> courseIds = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, McpGradeProposal> drafts = [];
    private readonly CatalogService catalog = new(store);

    public async Task<McpWireReply> InvokeAsync(McpWireRequest request)
    {
        if (request.Arguments.ValueKind != JsonValueKind.Object)
            return McpWireReply.Fail("Se esperaba un objeto con argumentos.");
        foreach (var id in drafts.Values.Where(item => item.ExpiresAt <= DateTimeOffset.UtcNow).Select(item => item.Id).ToArray())
            drafts.Remove(id);
        try
        {
            return request.Tool switch
            {
                McpTools.Semesters => Semesters(Parse<McpPageArgs>(request)),
                McpTools.Courses => Courses(Parse<McpCoursesArgs>(request)),
                McpTools.Summary => Summary(Parse<McpSummaryArgs>(request)),
                McpTools.Roster => Roster(Parse<McpRosterArgs>(request)),
                McpTools.Prepare => Prepare(Parse<McpPrepareArgs>(request)),
                McpTools.Apply => await ApplyAsync(Parse<McpApplyArgs>(request)),
                McpTools.Status => Status(Parse<McpStatusArgs>(request).OperationId),
                McpTools.Undo => await UndoAsync(Parse<McpStatusArgs>(request).OperationId),
                McpTools.CreateCourse => CreateCourse(Parse<McpCreateCourseArgs>(request)),
                McpTools.RegisterStudents => await RegisterStudentsAsync(Parse<McpRegisterStudentsArgs>(request)),
                McpTools.CreateActivities => await CreateActivitiesAsync(Parse<McpCreateActivitiesArgs>(request)),
                McpTools.Attendance => Attendance(Parse<McpAttendanceArgs>(request)),
                McpTools.CreateAttendanceWeek => await CreateWeekAsync(Parse<McpCreateWeekArgs>(request)),
                McpTools.UpdateAttendanceWeek => await UpdateWeekAsync(Parse<McpUpdateWeekArgs>(request)),
                McpTools.AttendanceWeekStatus => await SetWeekStatusAsync(Parse<McpWeekStatusArgs>(request)),
                McpTools.RecordAttendance => await RecordAttendanceAsync(Parse<McpRecordAttendanceArgs>(request)),
                McpTools.AttendanceGrading => await ConfigureAttendanceGradingAsync(Parse<McpAttendanceGradingArgs>(request)),
                McpTools.AttendanceConsolidated => AttendanceConsolidated(Parse<McpAttendanceConsolidatedArgs>(request)),
                McpTools.Bonuses => GradeBonuses(Parse<McpBonusQueryArgs>(request)),
                McpTools.SetBonuses => await SetGradeBonusesAsync(Parse<McpBonusSetArgs>(request)),
                _ => McpWireReply.Fail("Herramienta no reconocida.")
            };
        }
        catch (JsonException) { return McpWireReply.Fail("Los argumentos no coinciden con el esquema de la herramienta."); }
        catch (AcademicValidationException ex) { return McpWireReply.Fail(ex.Message); }
    }

    private McpWireReply Semesters(McpPageArgs args)
    {
        var items = Page(catalog.Semesters, args.Offset);
        return McpWireReply.Ok(new
        {
            nextOffset = NextOffset(args.Offset, items.Length),
            semesters = items.Take(PageSize).Select(semester => new { semesterRef = SemesterRef(semester), name = semester.Name })
        });
    }

    private McpWireReply Courses(McpCoursesArgs args)
    {
        var semester = FindSemester(args.SemesterRef);
        if (args.Query is { Length: > 256 }) return McpWireReply.Fail("La búsqueda admite hasta 256 caracteres.");
        var items = Page(catalog.Courses(semester.Id).Where(course =>
            string.IsNullOrWhiteSpace(args.Query) ||
            course.Name.Contains(args.Query, StringComparison.OrdinalIgnoreCase) ||
            course.Code.Contains(args.Query, StringComparison.OrdinalIgnoreCase) ||
            course.Group.Contains(args.Query, StringComparison.OrdinalIgnoreCase)), args.Offset);
        return McpWireReply.Ok(new
        {
            nextOffset = NextOffset(args.Offset, items.Length),
            courses = items.Take(PageSize).Select(course => Course(course, semester.Name)).ToArray()
        });
    }

    private McpWireReply CreateCourse(McpCreateCourseArgs args)
    {
        var semester = FindSemester(args.SemesterRef);
        var code = CourseField(args.Code, 64, "código");
        var name = CourseField(args.Name, 256, "nombre");
        var school = CourseField(args.School, 256, "escuela");
        var group = CourseField(args.Group, 128, "grupo", optional: true);
        var previous = catalog.Courses(semester.Id).SingleOrDefault(course =>
            string.Equals(course.Code, code, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(course.Group, group, StringComparison.OrdinalIgnoreCase));
        if (previous is not null)
        {
            if (previous.Name != name || previous.School != school)
                return McpWireReply.Fail("Ya existe ese código y grupo en el semestre con otros datos.");
            return McpWireReply.Ok(new { state = "already_exists", course = Course(previous, semester.Name) });
        }
        var created = catalog.CreateCourse(semester.Id, code, name, school, group);
        return McpWireReply.Ok(new { state = "created", course = Course(created, semester.Name) });
    }

    private McpWireReply Summary(McpSummaryArgs args)
    {
        var snapshot = store.ReadMcpCourse(ResolveCourse(args.CourseRef));
        var workspace = snapshot.Workspace;
        if (args.Cut is int number)
        {
            var cut = workspace.Cuts.SingleOrDefault(item => item.Number == number)
                ?? throw new AcademicValidationException("El corte no existe en la materia.");
            var targets = Page(EditableTargets(cut), args.Offset);
            return McpWireReply.Ok(new
            {
                course = Course(workspace), cut = cut.Number, label = Label(cut.Label), cut.IsLocked,
                cutVersion = EditVersion(workspace, snapshot.Revision, cut.Number),
                nextOffset = NextOffset(args.Offset, targets.Length),
                targets = targets.Take(PageSize).Select(t => new
                {
                    targetRef = TargetRef(workspace.CourseId, snapshot.Revision, number, t.Id),
                    t.Name, t.Weight, t.Group, t.Weighted
                }).ToArray()
            });
        }
        var results = AcademicPerformanceProjection.Build(workspace).Cuts.ToDictionary(cut => cut.Number);
        var cuts = Page(workspace.Cuts.OrderBy(cut => cut.Number), args.Offset);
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
        var id = ResolveCourse(args.CourseRef);
        var snapshot = store.ReadMcpCourse(id);
        var students = StudentPage(snapshot.Workspace, args.Offset);
        return McpWireReply.Ok(new
        {
            rosterVersion = EditVersion(snapshot.Workspace, snapshot.Revision),
            nextOffset = NextOffset(args.Offset, students.Length),
            students = students.Take(PageSize).Select(student => new { studentRef = StudentRef(id, student.Id), name = Label(student.FullName) })
        });
    }

    private McpWireReply Prepare(McpPrepareArgs args)
    {
        var id = ResolveCourse(args.CourseRef);
        if (args.RequestId == Guid.Empty || args.Grades is null || args.Grades.Length is < 1 or > 5000 ||
            args.Grades.Any(row => row is null || row.StudentRef is not { Length: 32 } || row.Grade is < 0 or > 5) ||
            args.Grades.Select(row => row.StudentRef).Distinct(StringComparer.Ordinal).Count() != args.Grades.Length)
            return McpWireReply.Fail("Envía entre 1 y 5000 estudiantes únicos con notas decimales de 0 a 5 y un identificador de solicitud.");

        var fingerprint = Fingerprint(args);
        if (store.FindMcpReceipt(args.RequestId) is { } receipt)
            return receipt.Fingerprint == fingerprint ? Receipt(receipt) : DifferentRequest();
        if (drafts.TryGetValue(args.RequestId, out var previous))
            return previous.Fingerprint == fingerprint ? Draft(previous) : DifferentRequest();
        if (drafts.Count >= 32) return McpWireReply.Fail("Espera a que venzan las vistas previas pendientes.");

        var snapshot = store.ReadMcpCourse(id);
        if (!snapshot.CurrentSchema) return McpWireReply.Fail("Abre y actualiza la materia en SIGNA antes de preparar notas.");
        var workspace = snapshot.Workspace;
        var target = workspace.Cuts.SelectMany(cut => EditableTargets(cut).Select(item => (Cut: cut, item.Id)))
            .FirstOrDefault(item => TargetRef(id, snapshot.Revision, item.Cut.Number, item.Id) == args.TargetRef);
        if (target.Cut is null) return McpWireReply.Fail("El destino cambió. Consulta nuevamente las actividades del corte.");
        if (target.Cut.IsLocked) return McpWireReply.Fail("El corte está bloqueado.");
        var students = workspace.Students.ToDictionary(student => StudentRef(id, student.Id), StringComparer.Ordinal);
        if (args.Grades.Any(row => !students.ContainsKey(row.StudentRef)))
            return McpWireReply.Fail("Una referencia de estudiante no pertenece a esta materia.");
        var grades = new AcademicCutReadIndex(target.Cut);
        var rows = args.Grades.Select(row =>
        {
            var student = students[row.StudentRef];
            return new McpGradeChange(student.Id, grades.Grade(student.Id, target.Id), row.Grade);
        }).Where(row => row.Before != row.After).ToArray();
        if (rows.Length == 0) return Operation(args.RequestId, "no_changes", 0, 0);
        var proposal = new McpGradeProposal(args.RequestId, id, target.Cut.Number, target.Id, snapshot.Revision,
            DateTimeOffset.UtcNow.AddMinutes(10), Array.AsReadOnly(rows), McpSnapshot.Hash(workspace), fingerprint);
        drafts.Add(proposal.Id, proposal);
        return Draft(proposal);
    }

    private async Task<McpWireReply> ApplyAsync(McpApplyArgs args)
    {
        if (store.FindMcpReceipt(args.OperationId) is { } receipt) return Receipt(receipt);
        if (!drafts.TryGetValue(args.OperationId, out var proposal))
            return McpWireReply.Fail("La propuesta no existe o venció. Prepara un lote nuevo.");
        if (!args.OverwriteExisting && proposal.Rows.Any(row => row.Before is not null))
            return McpWireReply.Fail("El lote reemplaza notas registradas. Aplica con overwriteExisting solo si el docente pidió reemplazarlas.");

        var service = OpenCourse(proposal.CourseId);
        await service.ApplyMcpGradesAsync(proposal);
        drafts.Remove(args.OperationId);
        return Operation(proposal.Id, "applied", proposal.Rows.Count, proposal.Rows.Count(row => row.Before is not null));
    }

    private McpWireReply Status(Guid id)
    {
        if (store.FindMcpReceipt(id) is { } receipt) return Receipt(receipt);
        return drafts.TryGetValue(id, out var proposal) ? Draft(proposal) : McpWireReply.Fail("No se encontró esa operación.");
    }

    private async Task<McpWireReply> UndoAsync(Guid id)
    {
        if (store.FindMcpReceipt(id) is not { } receipt) return McpWireReply.Fail("No se encontró el lote.");
        if (!receipt.Reverted)
        {
            var service = OpenCourse(receipt.CourseId);
            await service.RevertMcpGradesAsync(receipt, DateTimeOffset.UtcNow);
        }
        return Receipt(receipt with { Reverted = true });
    }

    private WorkspaceService OpenCourse(string id) => new(store.OpenCourse(id), initializeOrMigrate: false);

    private object Course(AcademicWorkspace workspace) => new
    {
        courseRef = RememberCourse(workspace.CourseId), name = Label(workspace.CourseName), code = Label(workspace.CourseCode),
        group = Label(workspace.GroupName), period = workspace.Period, studentCount = workspace.Students.Count
    };

    private object Course(CourseRecord course, string period) => new
    {
        courseRef = RememberCourse(course.Id), name = Label(course.Name), code = Label(course.Code), group = Label(course.Group),
        period, studentCount = course.StudentCount
    };

    private string RememberCourse(string id)
    {
        var reference = Alias("course", id);
        courseIds[reference] = id;
        return reference;
    }
    private string ResolveCourse(string reference) =>
        reference is not null && courseIds.TryGetValue(reference, out var id) ? id :
            throw new AcademicValidationException("La referencia de materia cambió. Consulta las materias del semestre.");
    private AcademicSemester FindSemester(string reference) =>
        catalog.Semesters.SingleOrDefault(semester => SemesterRef(semester) == reference)
        ?? throw new AcademicValidationException("Selecciona un semestre existente con signa_list_semesters.");
    private string SemesterRef(AcademicSemester semester) => Alias("semester", semester.Id);
    private string StudentRef(string course, string student) => Alias("student", $"{course}:{student}");
    private string TargetRef(string course, long revision, int cut, string id) =>
        Alias("target", FormattableString.Invariant($"{course}:{revision}:{cut}:{id}"));
    private string Alias(string kind, string id) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(references, Encoding.UTF8.GetBytes(kind + ":" + id)).AsSpan(0, 16));

    private static string Fingerprint(McpPrepareArgs args) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(args with
        {
            Grades = args.Grades.OrderBy(row => row.StudentRef, StringComparer.Ordinal)
                .Select(row => row with { Grade = decimal.Parse(row.Grade.ToString("G29", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture) }).ToArray()
        }, McpWire.Json)));
    private static McpWireReply DifferentRequest() => McpWireReply.Fail("El identificador ya se usó para otro lote.");
    private static McpWireReply Draft(McpGradeProposal value) =>
        Operation(value.Id, "pending", value.Rows.Count, value.Rows.Count(row => row.Before is not null));
    private static McpWireReply Receipt(McpGradeReceipt receipt) =>
        Operation(receipt.Id, receipt.Reverted ? "reverted" : "applied", receipt.Changes.Count, receipt.Changes.Count(row => row.Before is not null));
    private static McpWireReply Operation(Guid id, string state, int rows, int overwrites) =>
        McpWireReply.Ok(new { operationId = id, state, rows, overwrites });
    private static T Parse<T>(McpWireRequest request) =>
        request.Arguments.Deserialize<T>(McpWire.Json) ?? throw new JsonException();
    private static T[] Page<T>(IEnumerable<T> values, int offset) =>
        offset >= 0 ? values.Skip(offset).Take(PageSize + 1).ToArray() : throw new AcademicValidationException("La posición debe ser mayor o igual a cero.");
    private static Student[] StudentPage(AcademicWorkspace workspace, int offset) => Page(workspace.Students
        .OrderBy(student => student.FullName, StringComparer.OrdinalIgnoreCase).ThenBy(student => student.Id, StringComparer.Ordinal), offset);
    private static int? NextOffset(int offset, int count) => count > PageSize ? offset + PageSize : null;
    private static string CourseField(string? raw, int max, string label, bool optional = false)
    {
        var value = raw?.Trim() ?? "";
        if ((!optional && value.Length == 0) || value.Length > max || value.Any(char.IsControl))
            throw new AcademicValidationException($"Indica un {label} válido de hasta {max} caracteres.");
        return CourseText.Upper(value);
    }
    private static string Label(string text) => new(text.Take(256).Select(c =>
        char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format ? ' ' : c).ToArray());
    private static IEnumerable<(string Id, string Name, decimal? Weight, string? Group, bool Weighted)> EditableTargets(AcademicCut cut) =>
        cut.Groups.SelectMany(group => group.Mode == EvaluationMode.Direct
            ? [(group.Id, Label(group.Name), (decimal?)group.Weight, (string?)null, false)]
            : group.Activities.Select(activity =>
                (activity.Id, Label(activity.Name), activity.Weight, (string?)Label(group.Name), group.UseWeightedAverage)));
}
