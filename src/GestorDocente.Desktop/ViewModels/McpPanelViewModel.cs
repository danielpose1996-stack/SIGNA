using System.Globalization;
using GestorDocente.Application;
using GestorDocente.Application.Mcp;
using GestorDocente.Domain;

namespace GestorDocente.Desktop.ViewModels;

internal sealed class McpPanelViewModel : ObservableObject
{
    private readonly MainViewModel owner;
    private bool names;
    private bool import;
    private bool confirmed;
    private bool busy;
    private string message = "";
    private string state = "";
    private McpGradeProposal? review;
    private IReadOnlyList<ReviewCell> rows = [];
    private IReadOnlyList<McpGradeReceipt> history = [];
    public sealed record ReviewCell(string Name, string Document, string Before, string After);

    public McpPanelViewModel(MainViewModel owner)
    {
        this.owner = owner;
        EnableCommand = new(_ => Enable(), _ => CanEnable);
        DisableCommand = new(_ => owner.DisableMcp(), _ => Running && !Busy);
        ApproveCommand = new(_ => _ = DecideAsync(true), _ => review is not null && Confirmed && !Busy);
        RejectCommand = new(_ => _ = DecideAsync(false), _ => review is not null && !Busy);
        Refresh();
    }

    public bool Names
    {
        get => names;
        set
        {
            if (!Set(ref names, value)) return;
            if (!value) Import = false;
            Raise(nameof(CanPermitImport));
        }
    }
    public bool Import { get => import; set => Set(ref import, value); }
    public bool Confirmed { get => confirmed; set { if (Set(ref confirmed, value)) ApproveCommand.Refresh(); } }
    public bool Busy { get => busy; private set { if (Set(ref busy, value)) RefreshCommands(); } }
    public string Message { get => message; private set => Set(ref message, value); }
    public string State { get => state; private set => Set(ref state, value); }
    public string Course => owner.HasOpenCourse ? owner.CourseName : "Abre una materia para habilitar la integración.";
    public bool Running => owner.McpBroker?.Running == true;
    public bool CanEnable => owner.HasOpenCourse && !owner.FileBusy && !owner.Service.IsSaving && !Running && !Busy;
    public bool CanPermitImport => CanEnable && Names;
    public bool HasReview => review is not null;
    public bool CanUndo => UndoReceipt is not null && !Busy;
    private McpGradeReceipt? UndoReceipt => history.FirstOrDefault(receipt =>
        !receipt.Reverted && receipt.AppliedRevision == owner.Service.McpRevision &&
        owner.Service.Current.Cuts.Any(c => c.Number == receipt.Cut && !c.IsLocked));
    public IReadOnlyList<ReviewCell> Rows => rows;
    public string Destination => review is { } item ? TargetLabel(item.Cut, item.TargetId) : "";
    public string ReviewTotals => review is {} proposal
        ? $"{proposal.Rows.Count} notas propuestas · {proposal.Rows.Count(row => row.Before is not null)} reemplazos"
        : "No hay una propuesta pendiente.";
    public IReadOnlyList<string> History => history.Select(receipt =>
        $"{receipt.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm} · {receipt.Changes.Count} notas · {(receipt.Reverted ? "Revertida" : "Aplicada")}")
        .ToArray();
    public RelayCommand EnableCommand { get; }
    public RelayCommand DisableCommand { get; }
    public RelayCommand ApproveCommand { get; }
    public RelayCommand RejectCommand { get; }

    public void Refresh()
    {
        State = owner.McpBroker?.State ?? "Integración desactivada";
        var pending = owner.McpBroker?.Session.Pending;
        if (!ReferenceEquals(pending, review))
        {
            review = pending;
            Confirmed = false;
            rows = [];
            if (pending is not null)
            {
                var documents = owner.Service.Current.Students.ToDictionary(student => student.Id, student => student.Document);
                rows = pending.Rows.Select(row => new ReviewCell(ReviewText(row.StudentName), ReviewText(documents.GetValueOrDefault(row.StudentId) ?? ""),
                    Format(row.Before), Format(row.After))).ToArray();
            }
            foreach (var property in new[] { nameof(Rows), nameof(HasReview), nameof(Destination), nameof(ReviewTotals) })
                Raise(property);
        }
        RefreshCommands();
    }

    public async Task LoadHistoryAsync()
    {
        if (owner.McpCatalog is not { } catalog || !owner.HasOpenCourse) return;
        var courseId = owner.Service.Current.CourseId;
        try
        {
            history = await Task.Run(() => catalog.RecentMcpReceipts(courseId, DateTimeOffset.UtcNow));
            Raise(nameof(History));
            Raise(nameof(CanUndo));
        }
        catch (Exception ex) when (ex is AcademicValidationException or System.Data.Common.DbException or IOException)
        { Message = "No se pudo leer el historial MCP. Revisa el almacenamiento local."; }
    }

    public async Task UndoAsync(Func<string, Task<bool>> confirm)
    {
        if (Busy || UndoReceipt is not { } receipt) return;
        Busy = true;
        try
        {
            var target = TargetLabel(receipt.Cut, receipt.TargetId);
            if (!await confirm($"Se recuperarán las {receipt.Changes.Count} notas anteriores en {target}, incluidos los valores vacíos. ¿Deshacer el lote?")) return;
            using var guard = owner.BeginMcpWrite();
            await owner.Service.RevertMcpGradesAsync(receipt, DateTimeOffset.UtcNow);
            owner.McpBroker?.Session.Complete(receipt.Id, "reverted");
            Message = "Lote revertido. Las notas anteriores se recuperaron.";
        }
        catch (AcademicRefreshException)
        {
            owner.McpBroker?.Session.Complete(receipt.Id, "reverted");
            Message = "Lote revertido. Usa Actualizar para volver a cargar las notas.";
        }
        catch (AcademicValidationException ex) { Message = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Data.Common.DbException)
        { Message = "No se pudo revertir el lote en el almacenamiento local."; }
        finally { Busy = false; await LoadHistoryAsync(); Refresh(); }
    }

    private void Enable()
    {
        try
        {
            owner.EnableMcp(Names, Import);
            Message = "Solicita una consulta al asistente para abrir el canal local.";
        }
        catch (AcademicValidationException ex) { Message = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { Message = "No se pudo habilitar el canal privado. Cierra otras sesiones MCP y revisa los permisos de Windows."; }
        Refresh();
    }

    private async Task DecideAsync(bool approve)
    {
        if (Busy || (approve && !Confirmed) || review is not { } proposal || owner.McpBroker is not { } broker) return;
        if (!approve)
        {
            if (broker.Session.TakeForReview(proposal.Id, false)) Message = "Propuesta rechazada.";
            owner.UpdateMcpEntry();
            Refresh();
            return;
        }

        Busy = true;
        try
        {
            using var guard = owner.BeginMcpWrite();
            if (!broker.Session.TakeForReview(proposal.Id, true))
            {
                Message = "La propuesta venció o la sesión se cerró.";
                return;
            }
            try
            {
                await owner.Service.ApplyMcpGradesAsync(proposal);
                broker.Session.Complete(proposal.Id, "applied");
                Message = $"Lote aplicado. Se guardaron {proposal.Rows.Count} notas.";
            }
            catch (AcademicRefreshException)
            {
                broker.Session.Complete(proposal.Id, "applied_refresh_required");
                Message = "El lote se guardó. Usa Actualizar para volver a cargar las notas.";
            }
            catch (AcademicValidationException ex)
            { broker.Session.Complete(proposal.Id, "stale"); Message = ex.Message; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Data.Common.DbException)
            { broker.Session.Complete(proposal.Id, "failed"); Message = "No se pudo guardar el lote. Revisa el almacenamiento y solicita otra vista previa."; }
        }
        catch (AcademicValidationException ex) { Message = ex.Message; }
        finally
        {
            Busy = false;
            owner.UpdateMcpEntry();
            await LoadHistoryAsync();
            Refresh();
        }
    }

    private void RefreshCommands()
    {
        foreach (var property in new[] { nameof(Running), nameof(CanEnable), nameof(CanPermitImport), nameof(CanUndo) }) Raise(property);
        EnableCommand.Refresh();
        DisableCommand.Refresh();
        ApproveCommand.Refresh();
        RejectCommand.Refresh();
    }

    private string TargetLabel(int number, string target)
    {
        var cut = owner.Service.Current.Cuts.SingleOrDefault(item => item.Number == number);
        if (cut is null) return "Corte no disponible";
        foreach (var group in cut.Groups)
        {
            if (group.Mode == EvaluationMode.Direct && group.Id == target) return $"{cut.Label} · {group.Name}";
            var activity = group.Activities.SingleOrDefault(item => item.Id == target);
            if (group.Mode == EvaluationMode.SubActivities && activity is not null)
                return $"{cut.Label} · {group.Name} · {activity.Name}";
        }
        return $"{cut.Label} · actividad no disponible";
    }

    private static string Format(decimal? value) => value?.ToString("G29", CultureInfo.GetCultureInfo("es-CO")) ?? "Vacía";
    private static string ReviewText(string value) => new(value.Select(c =>
        char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format ? ' ' : c).ToArray());
}
