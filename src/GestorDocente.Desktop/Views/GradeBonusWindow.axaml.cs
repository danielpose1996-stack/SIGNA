using Avalonia.Controls;
using Avalonia.Interactivity;
using GestorDocente.Desktop.ViewModels;

namespace GestorDocente.Desktop.Views;

public partial class GradeBonusWindow : Window
{
    private bool confirmingClose,closingApproved;
    public GradeBonusWindow()
    {
        InitializeComponent();
        Closing+=ConfirmClosing;
    }
    private async void ConfirmClosing(object? sender,WindowClosingEventArgs args)
    {
        if(DataContext is not GradeBonusPanelViewModel model)return;
        if(model.IsSaving){args.Cancel=true;return;}
        if(closingApproved || !model.HasDraft)return;
        args.Cancel=true;
        if(confirmingClose)return;
        confirmingClose=true;
        try
        {
            if(await new ConfirmWindow("Hay bonificaciones con cambios pendientes de guardar. ¿Cerrar y descartar estos cambios?","Descartar y cerrar")
                {Width=550,Height=260}.ShowDialog<bool>(this))
            {
                closingApproved=true;
                Close();
            }
        }
        finally{confirmingClose=false;}
    }
    private void Dismiss(object? sender,RoutedEventArgs args)=>Close();
    private async void Save(object? sender,RoutedEventArgs args)
    {
        if(DataContext is GradeBonusPanelViewModel model)await model.SaveAsync();
    }
    private void Discard(object? sender,RoutedEventArgs args)
    {
        if(DataContext is GradeBonusPanelViewModel model)model.DiscardDraft();
    }
}
