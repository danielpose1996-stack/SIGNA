using ModelContextProtocol.Protocol;

namespace Signa.Mcp;

internal static partial class ToolCatalog
{
    private const string CourseProperty = """ "courseRef":{"type":"string","pattern":"^[a-f0-9]{32}$"} """;
    private const string CutProperty = """ "cut":{"type":"integer","minimum":1} """;
    private const string CutVersionProperty = """ "cutVersion":{"type":"string","pattern":"^[a-f0-9]{32}$"} """;
    private const string WeekRefProperty = """ "weekRef":{"type":"string","pattern":"^[a-f0-9]{32}$"} """;
    private const string WriteScope = CourseProperty + "," + CutProperty + "," + CutVersionProperty;
    private const string ScopeRequired = """ "courseRef","cut","cutVersion" """;
    private const string WeekScopeRequired = ScopeRequired + ""","weekRef" """;
    private const string OffsetProperty = """ "offset":{"type":"integer","minimum":0} """;
    private const string KindProperty = """ "kind":{"type":"string","enum":["class","activities"]} """;
    private const string DateProperty = """ "date":{"type":["string","null"],"format":"date"} """;
    private const string RecordsProperty = """
        "records":{
          "type":"array","minItems":1,"maxItems":5000,
          "items":{
            "type":"object","additionalProperties":false,"required":["studentRef","state"],
            "properties":{"studentRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},"state":{"enum":["P","A","J","T",null]}}
          }
        }
        """;

    private static Tool[] AttendanceTools() =>
    [
        AttendanceTool(McpTools.Attendance, "Consulta semanas activas y retiradas, nota por asistencia, porcentajes y registros del corte en páginas de 50 estudiantes. Obtén el cutVersion y weekRef para escribir. No resuelvas homónimos por orden: pide aclaración al docente.",
            CourseProperty + "," + CutProperty + "," + OffsetProperty, """ "courseRef","cut" """),
        AttendanceTool(McpTools.CreateAttendanceWeek, "Crea una semana de clase (class) o actividades (activities), con fecha opcional YYYY-MM-DD. Activa markAllPresent solo si el docente lo pidió. records puede indicar excepciones en el mismo guardado; P presente, A ausente, J justificada, T tarde o null para pendiente.",
            WriteScope + "," + KindProperty + "," + DateProperty + "," + """ "markAllPresent":{"type":"boolean"} """ + "," + RecordsProperty,
            ScopeRequired),
        AttendanceTool(McpTools.UpdateAttendanceWeek, "Edita el tipo y la fecha de una semana activa conservando los registros. Usa date=null para quitar la fecha, o envía su fecha actual si solo cambia el tipo.",
            WriteScope + "," + WeekRefProperty + "," + KindProperty + "," + DateProperty,
            WeekScopeRequired + ""","kind","date" """),
        AttendanceTool(McpTools.AttendanceWeekStatus, "Retira una semana activa o recupera una retirada, conservando sus registros. Para retirar, pide confirmación al docente y usa confirmed=true solo después de recibirla.",
            WriteScope + "," + WeekRefProperty + "," + """ "action":{"enum":["retire","restore"]},"confirmed":{"type":"boolean"} """,
            WeekScopeRequired + ""","action" """),
        AttendanceTool(McpTools.RecordAttendance, "Registra en un solo guardado P, A, J o T por estudiante para una semana, o null para dejar pendiente. Los omitidos conservan su estado. Si responde confirmation_required, informa cuántos estados se reemplazarían, pide confirmación y vuelve a enviar el mismo lote con overwriteExisting=true y el confirmationRef recibido.",
            WriteScope + "," + WeekRefProperty + "," + RecordsProperty + "," + """
            "overwriteExisting":{"type":"boolean"},"confirmationRef":{"type":"string","pattern":"^[a-f0-9]{32}$"}
            """,
            WeekScopeRequired + ""","records" """),
        AttendanceTool(McpTools.AttendanceGrading, "Activa o desactiva la nota independiente de asistencia. En la primera activación o para cambiar valores, envía las cuatro notas entre 0 y 5. Desactivar conserva las cuatro valoraciones y no cambia las calificaciones académicas.",
            WriteScope + "," + """
            "enabled":{"type":"boolean"},
            "present":{"type":"number","minimum":0,"maximum":5},
            "absent":{"type":"number","minimum":0,"maximum":5},
            "justified":{"type":"number","minimum":0,"maximum":5},
            "late":{"type":"number","minimum":0,"maximum":5}
            """, ScopeRequired + ""","enabled" """),
        AttendanceTool(McpTools.AttendanceConsolidated, "Consulta las faltas A de semanas activas por corte y total por estudiante, en páginas de 50.",
            CourseProperty + "," + OffsetProperty, """ "courseRef" """)
    ];

    private static Tool AttendanceTool(string name, string description, string properties, string required) =>
        Tool(name, description, "{" + properties + "}", required);
}
