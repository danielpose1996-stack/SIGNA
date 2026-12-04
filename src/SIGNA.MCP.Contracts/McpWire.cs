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
    public const string Attendance = "signa_get_attendance";
    public const string CreateAttendanceWeek = "signa_create_attendance_week";
    public const string UpdateAttendanceWeek = "signa_update_attendance_week";
    public const string AttendanceWeekStatus = "signa_set_attendance_week_status";
    public const string RecordAttendance = "signa_record_attendance";
    public const string AttendanceGrading = "signa_configure_attendance_grading";
    public const string AttendanceConsolidated = "signa_get_attendance_consolidated";
    public const string Bonuses = "signa_get_grade_bonuses";
    public const string SetBonuses = "signa_set_grade_bonuses";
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
public sealed record McpAttendanceArgs(string CourseRef, int Cut, int Offset = 0);
public sealed record McpAttendanceConsolidatedArgs(string CourseRef, int Offset = 0);
public sealed record McpAttendanceRow(string StudentRef, string? State);
public sealed record McpCreateWeekArgs(string CourseRef, int Cut, string CutVersion, string Kind = "class",
    DateOnly? Date = null, bool MarkAllPresent = false, McpAttendanceRow[]? Records = null);
public sealed record McpUpdateWeekArgs(string CourseRef, int Cut, string CutVersion, string WeekRef, string Kind, DateOnly? Date);
public sealed record McpWeekStatusArgs(string CourseRef, int Cut, string CutVersion, string WeekRef, string Action, bool Confirmed = false);
public sealed record McpRecordAttendanceArgs(string CourseRef, int Cut, string CutVersion, string WeekRef,
    McpAttendanceRow[] Records, bool OverwriteExisting = false, string? ConfirmationRef = null);
public sealed record McpAttendanceGradingArgs(string CourseRef, int Cut, string CutVersion, bool Enabled,
    decimal? Present = null, decimal? Absent = null, decimal? Justified = null, decimal? Late = null);
public sealed record McpBonusQueryArgs(string CourseRef, int Cut, string? TargetRef = null, int Offset = 0);
public sealed record McpBonusRow(string StudentRef, decimal? Points);
public sealed record McpBonusSetArgs(string CourseRef, int Cut, string CutVersion, string TargetRef, bool Enabled,
    bool ApplyToAll = false, decimal? Points = null, McpBonusRow[]? Rows = null,
    bool OverwriteExisting = false, string? ConfirmationRef = null);
