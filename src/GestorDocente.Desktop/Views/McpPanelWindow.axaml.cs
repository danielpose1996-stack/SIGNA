using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GestorDocente.Desktop.ViewModels;

namespace GestorDocente.Desktop.Views;

public partial class McpPanelWindow : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private McpPanelViewModel? Model => DataContext as McpPanelViewModel;
    public McpPanelWindow()
    {
        InitializeComponent();
        timer.Tick += (_, _) => Model?.Refresh();
        Opened += async (_, _) => { timer.Start(); if (Model is { } model) await model.LoadHistoryAsync(); };
        Closed += (_, _) => timer.Stop();
        Closing += (_, e) => { if (Model?.Busy == true) e.Cancel = true; };
    }

    private void ClosePanel(object? sender, RoutedEventArgs e) => Close();

    private async void Undo(object? sender, RoutedEventArgs e)
    {
        if (Model is { } model)
            await model.UndoAsync(message => new ConfirmWindow(message, "Deshacer lote MCP").ShowDialog<bool>(this));
    }
}
