using System.Text.Json;
using System.Text.Json.Serialization;

namespace Signa.Mcp;

public static class McpWire
{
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

}

public sealed record McpWireRequest(string Tool, JsonElement Arguments);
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
    public const string Apply = "signa_apply_grades_import";
    public const string Status = "signa_get_operation_status";
    public const string Undo = "signa_undo_grades_import";
    public const string CreateCourse = "signa_create_course";
    public const string RegisterStudents = "signa_register_students";
    public const string CreateActivities = "signa_create_activities";
}

public sealed record McpPageArgs(int Offset = 0);
public sealed record McpCoursesArgs(string SemesterRef, int Offset = 0, string? Query = null);
public sealed record McpSummaryArgs(string CourseRef, int? Cut = null, int Offset = 0);
public sealed record McpRosterArgs(string CourseRef, int Offset = 0);
public sealed record McpBatchRow(string StudentRef, decimal Grade);
public sealed record McpPrepareArgs(string CourseRef, string TargetRef, Guid RequestId, McpBatchRow[] Grades);
public sealed record McpApplyArgs(Guid OperationId, bool OverwriteExisting = false);
public sealed record McpStatusArgs(Guid OperationId);
public sealed record McpCreateCourseArgs(string SemesterRef, string Code, string Name, string School, string Group = "");
public sealed record McpRegisterStudentsArgs(string CourseRef, string RosterVersion, McpNewStudent[] Students);
public sealed record McpNewStudent(string Name, string? Document = null);
public sealed record McpCreateActivitiesArgs(string CourseRef, int Cut, string CutVersion, McpNewActivity[] Activities);
public sealed record McpNewActivity(string Name, decimal Weight, McpNewSubactivity[]? Subactivities = null);
public sealed record McpNewSubactivity(string Name, decimal? Weight = null);
