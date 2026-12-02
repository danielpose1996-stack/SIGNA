using Avalonia.Controls;
using Avalonia.Interactivity;
using GestorDocente.Desktop.ViewModels;

namespace GestorDocente.Desktop.Views;

public partial class GradeBonusWindow : Window
{
    public GradeBonusWindow()
    {
        InitializeComponent();
        Closing+=(_,args)=>{ if(DataContext is GradeBonusPanelViewModel {IsSaving:true})args.Cancel=true; };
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
