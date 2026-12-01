using Avalonia.Interactivity;
using GestorDocente.Desktop.ViewModels;

namespace GestorDocente.Desktop.Views;

public partial class MainWindow
{
    private async void OpenMcpPanel(object? sender, RoutedEventArgs e)
    {
        if (observed is not { McpAvailable: true, FileBusy: false } model) return;
        try { await ShowAcademicDialog(new McpPanelWindow { DataContext = new McpPanelViewModel(model) }); }
        catch (Exception ex) { model.Message = SafeError(ex); }
    }
}
