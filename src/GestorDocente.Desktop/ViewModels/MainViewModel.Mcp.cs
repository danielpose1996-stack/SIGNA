using Avalonia.Threading;
using GestorDocente.Application.Mcp;
using GestorDocente.Desktop.Services;
using GestorDocente.Domain;
using GestorDocente.Infrastructure;

namespace GestorDocente.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    internal SqliteCatalogStore? McpCatalog { get; init; }
    internal McpDesktopBroker? McpBroker { get; private set; }
    public bool McpAvailable => OperatingSystem.IsWindows() && McpCatalog is not null;
    public string McpEntryLabel => McpBroker?.Session.Pending is null ? "SIGNA MCP" : "SIGNA MCP · revisar lote";

    internal void EnableMcp(bool names, bool import)
    {
        if (!McpAvailable || McpCatalog is not { } catalog || !HasOpenCourse || FileBusy || Service.IsSaving)
            throw new AcademicValidationException("Abre una materia del catálogo y termina las operaciones pendientes.");
        if (McpBroker?.Running == true)
            throw new AcademicValidationException("Ya tienes una sesión MCP activa.");
        McpBroker = McpDesktopBroker.Start(new(Service.Current.CourseId, names, import, catalog.ReadMcpCourse), UpdateMcpEntry);
        UpdateMcpEntry();
    }

    internal void DisableMcp()
    {
        if (McpBroker is { Running: true } broker) broker.Stop();
        UpdateMcpEntry();
    }

    internal async Task StopMcpAsync()
    {
        DisableMcp();
        if (McpBroker is { } broker) await broker.Completion;
    }

    internal void UpdateMcpEntry() => Dispatcher.UIThread.Post(() => Raise(nameof(McpEntryLabel)));

    internal IDisposable BeginMcpWrite()
    {
        if (FileBusy || Service.IsSaving || !CanInteractWithWorkspace)
            throw new AcademicValidationException("Espera a que termine el guardado antes de aplicar el lote.");
        EnsureAcademicEditsSaved("aplicar el lote MCP");
        FileBusy = true;
        return new UpdateMaintenance(() => FileBusy = false);
    }
}
