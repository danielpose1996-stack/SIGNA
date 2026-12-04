using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace Signa.Mcp;

internal static partial class ToolCatalog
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
        Tool(McpTools.RegisterStudents, "Registra de una vez los estudiantes que pidió agregar el docente. Obtén rosterVersion del listado de esa materia. Si se pierde la respuesta, consulta primero el listado para verificar si se guardó.",
            """
            {
              "courseRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},
              "rosterVersion":{"type":"string","pattern":"^[a-f0-9]{32}$"},
              "students":{
                "type":"array","minItems":1,"maxItems":5000,
                "items":{
                  "type":"object","additionalProperties":false,"required":["name"],
                  "properties":{"name":{"type":"string","minLength":1,"maxLength":240},"document":{"type":"string","maxLength":80}}
                }
              }
            }
            """, """ "courseRef","rosterVersion","students" """),
        Tool(McpTools.CreateActivities, "Crea el plan inicial de actividades de un corte abierto y sin actividades. Obtén cutVersion del resumen del corte. Indica los porcentajes del docente, con total 100. Envía subactividades sin porcentajes para promedio simple o todas con porcentajes que sumen 100.",
            """
            {
              "courseRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},
              "cut":{"type":"integer","minimum":1},
              "cutVersion":{"type":"string","pattern":"^[a-f0-9]{32}$"},
              "activities":{
                "type":"array","minItems":1,
                "items":{
                  "type":"object","additionalProperties":false,"required":["name","weight"],
                  "properties":{
                    "name":{"type":"string","minLength":1,"maxLength":256},
                    "weight":{"type":"number","exclusiveMinimum":0,"maximum":100},
                    "subactivities":{
                      "type":"array",
                      "items":{
                        "type":"object","additionalProperties":false,"required":["name"],
                        "properties":{"name":{"type":"string","minLength":1,"maxLength":256},"weight":{"type":"number","minimum":0,"maximum":100}}
                      }
                    }
                  }
                }
              }
            }
            """, """ "courseRef","cut","cutVersion","activities" """),
        Tool(McpTools.Summary, "Consulta resultados agregados y cortes de la materia. Con cut, devuelve cutVersion y lista destinos editables de ese corte en páginas de 50.",
            """{"courseRef":{"type":"string","pattern":"^[a-f0-9]{32}$"},"cut":{"type":"integer","minimum":1},"offset":{"type":"integer","minimum":0}}""",
            """ "courseRef" """),
        Tool(McpTools.Roster, "Consulta nombres, referencias y rosterVersion de la lista de estudiantes. Usa nextOffset para continuar. Si hay homónimos o la correspondencia del archivo es ambigua, pide aclaración al docente.",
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
    }.Concat(AttendanceTools()).Concat(BonusTools()).ToDictionary(tool => tool.Name, StringComparer.Ordinal);

    private static Tool Tool(string name, string description, string properties, string required)
    {
        using var schema = JsonDocument.Parse(
            $$"""{"type":"object","additionalProperties":false,"properties":{{properties}},"required":[{{required}}]}""");
        return new() { Name = name, Description = description, InputSchema = schema.RootElement.Clone() };
    }
}
