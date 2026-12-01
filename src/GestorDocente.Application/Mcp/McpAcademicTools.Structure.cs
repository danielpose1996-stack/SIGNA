using System.Globalization;
using GestorDocente.Domain;
using Signa.Mcp;

namespace GestorDocente.Application.Mcp;

public sealed partial class McpAcademicTools
{
    private async Task<McpWireReply> RegisterStudentsAsync(McpRegisterStudentsArgs args)
    {
        var service = OpenCourse(ResolveCourse(args.CourseRef));
        EnsureEditVersion(service, args.RosterVersion, "Consulta nuevamente los estudiantes de la materia.");
        if (args.Students is not { Length: >= 1 and <= 5000 })
            return McpWireReply.Fail("Envía entre 1 y 5000 estudiantes por lote.");

        var names = new string[args.Students.Length];
        var documents = new string[args.Students.Length];
        for (var i = 0; i < args.Students.Length; i++)
        {
            var row = args.Students[i];
            if (row is null || !ValidText(row.Name, 240) || !ValidText(row.Document ?? "", 80, optional: true))
                return McpWireReply.Fail($"Fila {i + 1}: revisa el nombre completo y el documento opcional.");
            names[i] = row.Name.Trim();
            documents[i] = row.Document?.Trim() ?? "";
        }

        // The shared batch parser discards one terminal newline. Include it so an
        // empty document in the last row keeps its position in a mixed batch.
        var preview = StudentBatchPreview.Build(service.Current,
            string.Join('\n', names) + "\n", string.Join('\n', documents) + "\n");
        if (!preview.CanSave && preview.Rows.FirstOrDefault(row => row.Error.Length > 0) is { } invalid)
            return McpWireReply.Fail($"Fila {invalid.Number}: {invalid.Error}");
        await service.AddStudentsAsync(preview, confirmed: true);
        return McpWireReply.Ok(new { state = "registered", args.CourseRef, added = preview.Rows.Count, studentCount = service.Current.Students.Count });
    }

    private async Task<McpWireReply> CreateActivitiesAsync(McpCreateActivitiesArgs args)
    {
        var service = OpenCourse(ResolveCourse(args.CourseRef));
        var cut = service.Cut(args.Cut);
        EnsureEditVersion(service, args.CutVersion, "Consulta nuevamente el resumen de ese corte.", cut.Number);
        if (cut.IsLocked) return McpWireReply.Fail("El corte está bloqueado.");
        if (cut.Groups.Count > 0) return McpWireReply.Fail("El corte ya tiene actividades. Edita su configuración desde SIGNA.");
        if (args.Activities is not { Length: > 0 })
            return McpWireReply.Fail("Envía al menos una actividad con su porcentaje del corte.");

        List<EvaluationGroup> groups = [];
        foreach (var item in args.Activities)
        {
            if (item is null || !ValidText(item.Name, 256) || item.Weight is <= 0 or > 100)
                return McpWireReply.Fail("Cada actividad necesita un nombre y un porcentaje mayor que 0 y hasta 100.");
            var children = item.Subactivities ?? [];
            if (children.Any(child => child is null || !ValidText(child.Name, 256) || child.Weight is < 0 or > 100))
                return McpWireReply.Fail("Cada subactividad necesita un nombre y, si se indica, un porcentaje entre 0 y 100.");
            groups.Add(new()
            {
                Name = item.Name.Trim(),
                Weight = item.Weight,
                Mode = children.Length == 0 ? EvaluationMode.Direct : EvaluationMode.SubActivities,
                UseWeightedAverage = children.Any(child => child.Weight.HasValue),
                Activities = children.Select(child => new EvaluationActivity { Name = child.Name.Trim(), Weight = child.Weight }).ToList()
            });
        }

        await service.ConfigureGroupsAsync(cut.Number, groups);
        return McpWireReply.Ok(new
        {
            state = "created", args.CourseRef, cut = cut.Number, created = groups.Count,
            subactivities = groups.Sum(group => group.Activities.Count)
        });
    }

    private void EnsureEditVersion(WorkspaceService service, string version, string refresh, int? cut = null)
    {
        if (service.McpRevision is not long revision || version != EditVersion(service.Current, revision, cut))
            throw new AcademicValidationException($"La versión no corresponde a los datos actuales. {refresh}");
    }

    private string EditVersion(AcademicWorkspace workspace, long revision, int? cut = null) =>
        Alias("structure", FormattableString.Invariant($"{workspace.CourseId}:{revision}:{cut}:{McpSnapshot.Hash(workspace)}"));

    private static bool ValidText(string? raw, int limit, bool optional = false) =>
        raw is not null && raw.Length <= limit && (optional || !string.IsNullOrWhiteSpace(raw)) &&
        !raw.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format);
}
