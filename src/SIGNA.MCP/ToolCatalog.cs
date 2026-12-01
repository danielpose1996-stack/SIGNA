using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace Signa.Mcp;

internal static class ToolCatalog
{
    public static Dictionary<string, Tool> Create() => new[]
    {
        Tool(McpTools.Semesters, "Consulta el semestre autorizado en SIGNA.", """{}""", ""),
        Tool(McpTools.Courses, "Consulta la materia autorizada del semestre indicado.",
            """{"semesterRef":{"type":"string","pattern":"^[a-f0-9]{32}$"}}""", """ "semesterRef" """),
        Tool(McpTools.Summary, "Consulta resultados agregados y cortes de la materia. Con cut, lista destinos editables de ese corte en páginas de 50.",
            """{"courseRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},"cut":{"type":"integer","minimum":1},"offset":{"type":"integer","minimum":0}}""",
            """ "courseRef" """),
        Tool(McpTools.Roster, "Consulta nombres y referencias de estudiantes si el docente habilitó la lista nominal. Usa nextOffset para continuar. No infieras identidades de homónimos.",
            """{"courseRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},"offset":{"type":"integer","minimum":0}}""",
            """ "courseRef" """),
        Tool(McpTools.Prepare, "Prepara un lote de una columna editable por referencia de estudiante. Los pares no dependen del orden. Guarda únicamente cuando el docente aprueba en SIGNA. Reutiliza requestId al reintentar la misma propuesta.",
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
        Tool(McpTools.Status, "Consulta el estado de una propuesta de esta sesión. pending significa que el docente aún debe revisar en SIGNA.",
            """{"operationId":{"type":"string","format":"uuid"}}""", """ "operationId" """)
    }.ToDictionary(tool => tool.Name, StringComparer.Ordinal);

    private static Tool Tool(string name, string description, string properties, string required)
    {
        using var schema = JsonDocument.Parse(
            $$"""{"type":"object","additionalProperties":false,"properties":{{properties}},"required":[{{required}}]}""");
        return new() { Name = name, Description = description, InputSchema = schema.RootElement.Clone() };
    }
}
