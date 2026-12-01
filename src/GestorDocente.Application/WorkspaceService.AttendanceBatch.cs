using GestorDocente.Domain;

namespace GestorDocente.Application;

public sealed partial class WorkspaceService
{
    internal async Task AddWeekWithAttendanceAsync(int number, WeekKind kind, DateOnly? date, bool markAllPresent,
        IReadOnlyDictionary<string, AttendanceState?> records)
    {
        ValidateAttendanceBatch(records);
        var students = Current.Students;
        await ChangeAsync(number, cut =>
        {
            var week = CreateWeek(cut, kind, date, markAllPresent, students);
            ReplaceAttendance(cut, week, records);
        }, new(WorkspaceChangeKind.Structure, number));
    }

    internal async Task<(int Changed, int Overwrites, bool RequiresConfirmation)> SetAttendanceBatchAsync(
        int number, int week, IReadOnlyDictionary<string, AttendanceState?> records, bool overwriteExisting)
    {
        EnsureCutEditable(number);
        ValidateAttendanceBatch(records);
        var cut = Cut(number);
        if (!cut.Weeks.Any(item => item.Number == week))
            throw new AcademicValidationException("La semana ya no está activa. Actualiza la materia.");

        var previous = cut.Attendance.Where(item => item.WeekNumber == week)
            .ToDictionary(item => item.StudentId, item => item.State, StringComparer.Ordinal);
        var changes = new Dictionary<string, AttendanceState?>(StringComparer.Ordinal);
        var overwrites = 0;
        foreach (var (student, state) in records)
        {
            AttendanceState? before = previous.TryGetValue(student, out var stored) ? stored : null;
            if (before == state) continue;
            changes.Add(student, state);
            if (before is not null) overwrites++;
        }

        if (overwrites > 0 && !overwriteExisting) return (changes.Count, overwrites, true);
        if (changes.Count > 0)
            await ChangeAsync(number, target => ReplaceAttendance(target, week, changes), new(WorkspaceChangeKind.Structure, number));
        return (changes.Count, overwrites, false);
    }

    private void ValidateAttendanceBatch(IReadOnlyDictionary<string, AttendanceState?> records)
    {
        var students = Current.Students.Select(student => student.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var (student, state) in records)
        {
            if (!students.Contains(student)) throw new AcademicValidationException("El lote contiene estudiantes que no pertenecen a la materia.");
            ValidateAttendanceState(state);
        }
    }

    private static void ReplaceAttendance(AcademicCut cut, int week, IReadOnlyDictionary<string, AttendanceState?> records)
    {
        if (records.Count == 0) return;
        cut.Attendance.RemoveAll(item => item.WeekNumber == week && records.ContainsKey(item.StudentId));
        foreach (var (student, state) in records)
            if (state is { } assigned) cut.Attendance.Add(new(student, week, assigned));
    }
}
