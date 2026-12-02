using Avalonia.Controls;
using Avalonia.Interactivity;
using GestorDocente.Desktop.ViewModels;

namespace GestorDocente.Desktop.Views;

public partial class GradeBonusWindow : Window
{
    public GradeBonusWindow()
    {
        InitializeComponent();
        Closing+=(_,args)=>{ if(DataContext is GradeBonusViewModel {IsSaving:true})args.Cancel=true; };
    }
    private void Dismiss(object? sender,RoutedEventArgs args)=>Close();
    private async void Save(object? sender,RoutedEventArgs args)
    {
        if(DataContext is GradeBonusViewModel model && await model.SaveAsync())Close();
    }
}
