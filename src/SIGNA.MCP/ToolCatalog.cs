using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace Signa.Mcp;

internal static class ToolCatalog
{
    public static Dictionary<string, Tool> Create() => new[]
    {
        Tool(McpTools.Semesters, "Consulta los semestres del perfil local de SIGNA en páginas de 50.",
            """{"offset":{"type":"integer","minimum":0}}""", ""),
        Tool(McpTools.Courses, "Consulta las materias del semestre indicado. Puedes filtrar por nombre, código o grupo.",
            """{"semesterRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},"offset":{"type":"integer","minimum":0},"query":{"type":"string","maxLength":256}}""",
            """ "semesterRef" """),
        Tool(McpTools.CreateCourse, "Crea directamente una materia en un semestre existente, con los datos solicitados por el docente. Repetir los mismos datos devuelve la materia existente.",
            """
            {
              "semesterRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},
              "code":{"type":"string","minLength":1,"maxLength":64},
              "name":{"type":"string","minLength":1,"maxLength":256},
              "school":{"type":"string","minLength":1,"maxLength":256},
              "group":{"type":"string","maxLength":128}
            }
            """, """ "semesterRef","code","name","school" """),
        Tool(McpTools.Summary, "Consulta resultados agregados y cortes de la materia. Con cut, lista destinos editables de ese corte en páginas de 50.",
            """{"courseRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},"cut":{"type":"integer","minimum":1},"offset":{"type":"integer","minimum":0}}""",
            """ "courseRef" """),
        Tool(McpTools.Roster, "Consulta solo nombres y referencias de estudiantes. Usa nextOffset para continuar. Si hay homónimos o la correspondencia del archivo es ambigua, pide aclaración al docente.",
            """{"courseRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},"offset":{"type":"integer","minimum":0}}""",
            """ "courseRef" """),
        Tool(McpTools.Prepare, "Valida el lote pedido para una columna de notas. Los pares no dependen del orden. Si el lote está pendiente, aplica con signa_apply_grades_import. Reutiliza requestId al reintentar la misma propuesta.",
            """
            {
              "courseRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},
              "targetRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},
              "requestId":{"type":"string","format":"uuid"},
              "grades":{
                "type":"array","minItems":1,"maxItems":5000,
                "items":{
                  "type":"object","additionalProperties":false,"required":["studentRef","grade"],
                  "properties":{"studentRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},"grade":{"type":"number","minimum":0,"maximum":5}}
                }
              }
            }
            """, """ "courseRef","targetRef","requestId","grades" """),
        Tool(McpTools.Apply, "Guarda directamente el lote preparado en SIGNA. Usa overwriteExisting=true solo si el docente solicitó sustituir notas ya registradas.",
            """{"operationId":{"type":"string","format":"uuid"},"overwriteExisting":{"type":"boolean"}}""", """ "operationId" """),
        Tool(McpTools.Status, "Consulta si un lote está pendiente, aplicado o revertido. Comparte su identificador con el docente.",
            """{"operationId":{"type":"string","format":"uuid"}}""", """ "operationId" """),
        Tool(McpTools.Undo, "Deshace el lote indicado solo si el docente lo pide, el corte sigue abierto y su revisión no cambió.",
            """{"operationId":{"type":"string","format":"uuid"}}""", """ "operationId" """)
    }.ToDictionary(tool => tool.Name, StringComparer.Ordinal);

    private static Tool Tool(string name, string description, string properties, string required)
    {
        using var schema = JsonDocument.Parse(
            $$"""{"type":"object","additionalProperties":false,"properties":{{properties}},"required":[{{required}}]}""");
        return new() { Name = name, Description = description, InputSchema = schema.RootElement.Clone() };
    }
}
