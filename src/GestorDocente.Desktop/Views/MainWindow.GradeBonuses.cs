using GestorDocente.Desktop.ViewModels;

namespace GestorDocente.Desktop.Views;

public partial class MainWindow
{
    internal async Task OpenGradeBonusAsync(string? groupId=null)
    {
        if(observed is not {} model || model.FileBusy || model.Service.IsSaving)return;
        try
        {
            using var operation=model.BeginCutConfiguration();
            var dialog=new GradeBonusWindow {DataContext=new GradeBonusPanelViewModel(model.Service,model.SelectedCut,groupId)};
            ModalOverlay.IsVisible=true;
            try{await dialog.ShowDialog(this);}
            finally{ModalOverlay.IsVisible=false;}
        }
        catch(Exception ex){model.Message=SafeError(ex);}
    }
}
