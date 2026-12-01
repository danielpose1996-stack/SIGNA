using System.Text.Json;
using GestorDocente.Application;
using GestorDocente.Application.Mcp;
using GestorDocente.Domain;
using Microsoft.Data.Sqlite;

namespace GestorDocente.Infrastructure;

public sealed partial class SqliteCatalogStore
{
    public McpCourseSnapshot ReadMcpCourse(string courseId)
    {
        var store = new CourseStore(McpReadConnectionString(), courseId, null);
        var workspace = store.Load() ?? throw new AcademicValidationException("La materia no está disponible.");
        var current = workspace.SchemaVersion == AcademicWorkspace.CurrentSchemaVersion;
        return new(WorkspaceMigration.Upgrade(workspace), store.Revision, current);
    }

    public IReadOnlyList<McpGradeReceipt> RecentMcpReceipts(string courseId, DateTimeOffset now)
    {
        using var db = new SqliteConnection(McpReadConnectionString());
        db.Open();
        if (!HasMcpJournal(db)) return [];
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT payload,reverted FROM mcp_grade_operations
            WHERE course_id=$course AND created_at>=$since
            ORDER BY created_at DESC LIMIT 20
            """;
        cmd.Parameters.AddWithValue("$course", courseId);
        cmd.Parameters.AddWithValue("$since", (now - McpGradeReceipt.UndoWindow).ToUnixTimeSeconds());
        using var reader = cmd.ExecuteReader();
        List<McpGradeReceipt> receipts = [];
        while (reader.Read())
            receipts.Add(ReadReceipt(reader.GetString(0)) with { Reverted = reader.GetBoolean(1) });
        return receipts.AsReadOnly();
    }

    private string McpReadConnectionString() =>
        new SqliteConnectionStringBuilder(connectionString) { Mode = SqliteOpenMode.ReadOnly }.ToString();

    internal static bool HasMcpJournal(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='mcp_grade_operations'";
        return cmd.ExecuteScalar() is not null;
    }

    internal static McpGradeReceipt ReadReceipt(string payload)
    {
        if (payload.Length > 1_048_576) throw new AcademicValidationException("El historial MCP supera el tamaño admitido.");
        McpGradeReceipt? receipt;
        try { receipt = JsonSerializer.Deserialize<McpGradeReceipt>(payload); }
        catch (JsonException) { throw new AcademicValidationException("El historial MCP no se puede leer."); }
        if (receipt is null || receipt.Id == Guid.Empty || string.IsNullOrWhiteSpace(receipt.CourseId) ||
            string.IsNullOrWhiteSpace(receipt.TargetId) || receipt.AppliedRevision < 1 || receipt.Cut < 1 ||
            receipt.Changes is null || receipt.Changes.Count is < 1 or > 5000 ||
            receipt.Changes.Any(row => row is null || string.IsNullOrWhiteSpace(row.StudentId) || row.Before is < 0 or > 5 || row.After is < 0 or > 5) ||
            receipt.Changes.Select(row => row.StudentId).Distinct(StringComparer.Ordinal).Count() != receipt.Changes.Count)
            throw new AcademicValidationException("El historial MCP contiene una operación inválida.");
        return receipt;
    }

    private static void SaveMcpReceipt(SqliteConnection db, SqliteTransaction tx, McpGradeReceipt receipt, bool undo)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS mcp_grade_operations(
                id TEXT PRIMARY KEY, course_id TEXT NOT NULL REFERENCES courses(id) ON DELETE CASCADE,
                created_at INTEGER NOT NULL, payload TEXT NOT NULL, reverted INTEGER NOT NULL CHECK(reverted IN (0,1)));
            CREATE INDEX IF NOT EXISTS mcp_grade_operations_course ON mcp_grade_operations(course_id,created_at);
            """;
        cmd.ExecuteNonQuery();
        var now = DateTimeOffset.UtcNow;
        cmd.CommandText = "DELETE FROM mcp_grade_operations WHERE created_at<$since";
        cmd.Parameters.AddWithValue("$since", (now - McpGradeReceipt.UndoWindow).ToUnixTimeSeconds());
        cmd.ExecuteNonQuery();
        cmd.Parameters.Clear();
        cmd.Parameters.AddWithValue("$id", receipt.Id.ToString("N"));
        cmd.Parameters.AddWithValue("$course", receipt.CourseId);
        cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(receipt));
        if (undo)
        {
            if (now < receipt.CreatedAt || now - receipt.CreatedAt > McpGradeReceipt.UndoWindow)
                throw new AcademicValidationException("La operación MCP ya no se puede revertir.");
            cmd.CommandText = "UPDATE mcp_grade_operations SET reverted=1 WHERE id=$id AND course_id=$course AND payload=$payload AND reverted=0";
        }
        else
        {
            cmd.CommandText = "INSERT INTO mcp_grade_operations(id,course_id,created_at,payload,reverted) VALUES($id,$course,$created,$payload,0)";
            cmd.Parameters.AddWithValue("$created", receipt.CreatedAt.ToUnixTimeSeconds());
        }
        if (cmd.ExecuteNonQuery() != 1)
            throw new AcademicValidationException("La operación MCP cambió. No se guardó el lote.");
    }
}
