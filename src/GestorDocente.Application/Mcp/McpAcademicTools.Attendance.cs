using System.Text.Json;
using GestorDocente.Domain;
using Signa.Mcp;

namespace GestorDocente.Application.Mcp;

public sealed partial class McpAcademicTools
{
    private McpWireReply Attendance(McpAttendanceArgs args)
    {
        var snapshot = store.ReadMcpCourse(ResolveCourse(args.CourseRef));
        var workspace = snapshot.Workspace;
        var cut = workspace.Cuts.SingleOrDefault(item => item.Number == args.Cut)
            ?? throw new AcademicValidationException("El corte no existe en la materia.");
        var weeks = cut.DisplayWeeks;
        var active = weeks.Select(week => week.Number).ToHashSet();
        var results = AttendanceSummary.From(cut.Attendance.Where(item => active.Contains(item.WeekNumber))
            .Select(item => (AttendanceState?)item.State));
        var index = new AcademicCutReadIndex(cut);
        var students = StudentPage(workspace, args.Offset);
        return McpWireReply.Ok(new
        {
            course = Course(workspace), cut = cut.Number, label = Label(cut.Label), cut.IsLocked,
            cutVersion = EditVersion(workspace, snapshot.Revision, cut.Number),
            weeks = weeks.Select(week => DescribeWeek(workspace.CourseId, cut.Number, week)),
            retiredWeeks = cut.RemovedWeeks.Select(week => DescribeWeek(workspace.CourseId, cut.Number, week)),
            group = AttendanceMetrics(results), grading = cut.AttendanceGrading,
            nextOffset = NextOffset(args.Offset, students.Length),
            students = students.Take(PageSize).Select(student => new
            {
                studentRef = StudentRef(workspace.CourseId, student.Id), name = Label(student.FullName),
                summary = AttendanceMetrics(AttendanceSummary.From(weeks.Select(week => index.Attendance(student.Id, week.Number)))),
                attendanceGrade = index.AttendanceGrade(student.Id),
                records = weeks.Select(week => new { number = week.DisplayNumber, state = AttendanceCode(index.Attendance(student.Id, week.Number)) })
            })
        });
    }

    private McpWireReply AttendanceConsolidated(McpAttendanceConsolidatedArgs args)
    {
        var workspace = store.ReadMcpCourse(ResolveCourse(args.CourseRef)).Workspace;
        var cuts = workspace.Cuts.OrderBy(cut => cut.Number).ToArray();
        var index = new AttendanceAbsenceReadIndex(cuts);
        var students = StudentPage(workspace, args.Offset);
        return McpWireReply.Ok(new
        {
            course = Course(workspace), cuts = cuts.Select(cut => new { cut.Number, label = Label(cut.Label) }),
            nextOffset = NextOffset(args.Offset, students.Length),
            students = students.Take(PageSize).Select(student => new
            {
                studentRef = StudentRef(workspace.CourseId, student.Id), name = Label(student.FullName),
                absences = cuts.Select(cut => new { cut = cut.Number, count = index.Count(cut.Number, student.Id) }),
                totalAbsences = index.Total(student.Id)
            })
        });
    }

    private async Task<McpWireReply> CreateWeekAsync(McpCreateWeekArgs args)
    {
        var service = OpenAttendanceCut(args.CourseRef, args.Cut, args.CutVersion);
        await service.AddWeekWithAttendanceAsync(args.Cut, ParseWeekKind(args.Kind), args.Date, args.MarkAllPresent,
            ResolveAttendanceRows(service.Current, args.Records ?? [], allowEmpty: true));
        var week = service.Cut(args.Cut).DisplayWeeks.Last();
        return McpWireReply.Ok(new
        {
            state = "created", args.CourseRef, args.Cut,
            week = DescribeWeek(service.Current.CourseId, args.Cut, week),
            recorded = service.Cut(args.Cut).Attendance.Count(item => item.WeekNumber == week.Number)
        });
    }

    private async Task<McpWireReply> UpdateWeekAsync(McpUpdateWeekArgs args)
    {
        var service = OpenAttendanceCut(args.CourseRef, args.Cut, args.CutVersion);
        var week = ResolveWeek(service, args.Cut, args.WeekRef);
        var kind = ParseWeekKind(args.Kind);
        if (week.Kind != kind || week.Date != args.Date)
            await service.EditWeekAsync(args.Cut, week.Number, kind, args.Date);
        return McpWireReply.Ok(new { state = "updated", args.CourseRef, args.Cut, args.WeekRef });
    }

    private async Task<McpWireReply> SetWeekStatusAsync(McpWeekStatusArgs args)
    {
        var service = OpenAttendanceCut(args.CourseRef, args.Cut, args.CutVersion);
        switch (args.Action)
        {
            case "retire" when args.Confirmed:
                await service.RemoveWeekAsync(args.Cut, ResolveWeek(service, args.Cut, args.WeekRef).Number);
                return McpWireReply.Ok(new { state = "retired", args.CourseRef, args.Cut, args.WeekRef });
            case "retire":
                return McpWireReply.Fail("Pide confirmación al docente antes de retirar la semana de los reportes y cálculos.");
            case "restore":
                await service.RestoreWeekAsync(args.Cut, ResolveWeek(service, args.Cut, args.WeekRef, retired: true).Number);
                return McpWireReply.Ok(new { state = "restored", args.CourseRef, args.Cut, args.WeekRef });
            default:
                return McpWireReply.Fail("Elige retire para retirar o restore para recuperar.");
        }
    }

    private async Task<McpWireReply> RecordAttendanceAsync(McpRecordAttendanceArgs args)
    {
        var service = OpenAttendanceCut(args.CourseRef, args.Cut, args.CutVersion);
        var week = ResolveWeek(service, args.Cut, args.WeekRef);
        var rows = ResolveAttendanceRows(service.Current, args.Records);
        var confirmation = Alias("attendance-overwrite", JsonSerializer.Serialize(new
        {
            args.CutVersion, args.WeekRef, rows = rows.OrderBy(row => row.Key, StringComparer.Ordinal)
        }, McpWire.Json));
        var result = await service.SetAttendanceBatchAsync(args.Cut, week.Number, rows,
            args.OverwriteExisting && args.ConfirmationRef == confirmation);
        return McpWireReply.Ok(new
        {
            state = result.RequiresConfirmation ? "confirmation_required" : result.Changed == 0 ? "unchanged" : "recorded",
            args.CourseRef, args.Cut, args.WeekRef, result.Changed, result.Overwrites,
            confirmationRef = result.RequiresConfirmation ? confirmation : null
        });
    }

    private async Task<McpWireReply> ConfigureAttendanceGradingAsync(McpAttendanceGradingArgs args)
    {
        var service = OpenAttendanceCut(args.CourseRef, args.Cut, args.CutVersion);
        var previous = service.Cut(args.Cut).AttendanceGrading;
        var hasValues = args.Present is not null || args.Absent is not null || args.Justified is not null || args.Late is not null;
        AttendanceGradePolicy? policy = previous is null ? null : previous with { Enabled = args.Enabled };
        if (hasValues)
        {
            if (!args.Enabled || args.Present is not decimal present || args.Absent is not decimal absent ||
                args.Justified is not decimal justified || args.Late is not decimal late)
                return McpWireReply.Fail("Para fijar valoraciones, activa la nota y envía los cuatro valores entre 0 y 5.");
            policy = new(true, present, absent, justified, late);
        }
        if (args.Enabled && policy is null)
            return McpWireReply.Fail("Para activar la nota por primera vez envía las cuatro valoraciones entre 0 y 5.");
        if (policy is not null && policy != previous)
            await service.ConfigureAttendanceGradingAsync(args.Cut, policy);
        return McpWireReply.Ok(new { state = "configured", args.CourseRef, args.Cut, grading = policy });
    }

    private WorkspaceService OpenAttendanceCut(string courseRef, int cut, string cutVersion)
    {
        var service = OpenCourse(ResolveCourse(courseRef));
        EnsureEditVersion(service, cutVersion, "Consulta nuevamente las asistencias de ese corte.", cut);
        if (service.Cut(cut).IsLocked) throw new AcademicValidationException("El corte está bloqueado.");
        return service;
    }

    private AttendanceWeek ResolveWeek(WorkspaceService service, int number, string reference, bool retired = false)
    {
        var cut = service.Cut(number);
        return (retired ? cut.RemovedWeeks : cut.Weeks).SingleOrDefault(week => WeekRef(service.Current.CourseId, number, week.Number) == reference)
            ?? throw new AcademicValidationException("La semana no corresponde al corte o estado solicitado. Consulta las semanas otra vez.");
    }

    private Dictionary<string, AttendanceState?> ResolveAttendanceRows(AcademicWorkspace workspace, McpAttendanceRow[]? rows, bool allowEmpty = false)
    {
        if (rows is null || rows.Length > 5000 || (!allowEmpty && rows.Length == 0))
            throw new AcademicValidationException("Envía entre 1 y 5000 registros de estudiantes distintos.");
        Dictionary<string, AttendanceState?> records = new(StringComparer.Ordinal);
        if (rows.Length == 0) return records;
        var students = workspace.Students.ToDictionary(student => StudentRef(workspace.CourseId, student.Id), student => student.Id, StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row?.StudentRef is not { } reference || !students.TryGetValue(reference, out var student))
                throw new AcademicValidationException("La referencia de estudiante no pertenece a la materia. Consulta la lista actual.");
            var state = row.State switch
            {
                null => (AttendanceState?)null,
                "P" => AttendanceState.Present,
                "A" => AttendanceState.Absent,
                "J" => AttendanceState.Justified,
                "T" => AttendanceState.Late,
                _ => throw new AcademicValidationException("Usa P, A, J, T o null para dejar pendiente.")
            };
            if (!records.TryAdd(student, state)) throw new AcademicValidationException("El lote repite un estudiante.");
        }
        return records;
    }

    private static string? AttendanceCode(AttendanceState? state) => state switch
    {
        AttendanceState.Present => "P", AttendanceState.Absent => "A", AttendanceState.Justified => "J", AttendanceState.Late => "T",
        AttendanceState.NoClass => "Sin clase", _ => null
    };

    private static WeekKind ParseWeekKind(string value) => value switch
    {
        "class" => WeekKind.Class, "activities" => WeekKind.Activities,
        _ => throw new AcademicValidationException("Elige class para clase o activities para actividades.")
    };

    private object DescribeWeek(string courseId, int cut, AttendanceWeek week) => new
    {
        weekRef = WeekRef(courseId, cut, week.Number), number = week.DisplayNumber,
        kind = week.Kind == WeekKind.Class ? "class" : "activities", week.Date
    };

    private string WeekRef(string courseId, int cut, int week) => Alias("attendance-week", FormattableString.Invariant($"{courseId}:{cut}:{week}"));

    private static object AttendanceMetrics(AttendanceSummary summary) => new
    {
        summary.Present, summary.Absent, summary.Justified, summary.Late, summary.Percentage,
        classification = AttendanceFormatting.Status(summary.Classification)
    };
}
