using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Signa.Mcp;

public static class McpWire
{
    public const int Version = 1;
    public const int MaxFrame = 1024 * 1024;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        MaxDepth = 24
    };

    public static async Task WriteAsync<T>(Stream stream, T value, CancellationToken token)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        if (payload.Length > MaxFrame) throw new InvalidDataException("Mensaje MCP demasiado grande.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, token);
        await stream.WriteAsync(payload, token);
        await stream.FlushAsync(token);
    }

    public static async Task<T> ReadAsync<T>(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 1 or > MaxFrame) throw new InvalidDataException("Tamaño de mensaje MCP inválido.");
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, token);
        return JsonSerializer.Deserialize<T>(payload, Json) ?? throw new JsonException("Mensaje MCP vacío.");
    }
}

public sealed record McpWireRequest(int Version, string Tool, JsonElement Arguments);
public sealed record McpWireReply(bool Success, string? Error, JsonElement Data)
{
    public static McpWireReply Fail(string error) => new(false, error, JsonSerializer.SerializeToElement<object?>(null));
    public static McpWireReply Ok<T>(T value) => new(true, null, JsonSerializer.SerializeToElement(value, McpWire.Json));
}

public static class McpTools
{
    public const string Semesters = "signa_list_semesters";
    public const string Courses = "signa_list_courses";
    public const string Summary = "signa_get_course_summary";
    public const string Roster = "signa_list_grade_roster";
    public const string Prepare = "signa_prepare_grades_import";
    public const string Status = "signa_get_operation_status";
}

public sealed record McpNoArguments;
public sealed record McpCoursesArgs(string SemesterRef);
public sealed record McpSummaryArgs(string CourseRef, int? Cut = null, int Offset = 0);
public sealed record McpRosterArgs(string CourseRef, int Offset = 0);
public sealed record McpBatchRow(string StudentRef, decimal Grade);
public sealed record McpPrepareArgs(string CourseRef, string TargetRef, Guid RequestId, McpBatchRow[] Grades);
public sealed record McpStatusArgs(Guid OperationId);
