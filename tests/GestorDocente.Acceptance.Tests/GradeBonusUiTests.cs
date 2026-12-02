using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using GestorDocente.Application;
using GestorDocente.Desktop.ViewModels;
using GestorDocente.Desktop.Views;
using GestorDocente.Domain;
using Xunit;

namespace GestorDocente.Acceptance.Tests;

public sealed class GradeBonusUiTests
{
    [AvaloniaFact]
    public async Task Average_context_opens_the_dialog_and_group_and_individual_drafts_save_once()
    {
        var store=new Store();
        var service=new WorkspaceService(store);
        var mainModel=new MainViewModel(service);
        mainModel.NavigateCommand.Execute("Notas");
        var main=new MainWindow {DataContext=mainModel};
        main.Show();
        try
        {
            var notes=main.FindControl<NotesView>("RetainedNotes")!;
            var columns=notes.FindControl<DataGrid>("GradesTable")!.Columns;
            var heading=columns.Select(column=>column.Header).OfType<TextBlock>().First(text=>text.Text!.StartsWith("Promedio Talleres"));
            var action=Assert.IsType<MenuItem>(Assert.Single(heading.ContextMenu!.Items));
            action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var dialog=Assert.Single(main.OwnedWindows.OfType<GradeBonusWindow>());
            var model=Assert.IsType<GradeBonusViewModel>(dialog.DataContext);
            Assert.Same(model.VisibleRows,dialog.FindControl<DataGrid>("GradeBonusTable")!.ItemsSource);
            Assert.False(model.CanEditRows);
            model.Enabled=true;
            model.Search="Carlos";
            var student=Assert.Single(model.VisibleRows);
            model.GroupInput="0,5";
            Assert.True(model.ApplyToGroupCommand.CanExecute(null));
            model.ApplyToGroupCommand.Execute(null);
            Assert.Equal(0.5m,student.Value);
            student.Input="5.1";
            Assert.False(model.CanSave);
            student.Input="0.25";
            var previous=mainModel.GradeRows.Single(row=>row.Student.Id==student.Student.Id).TotalValue!.Value;
            Assert.True(await model.SaveAsync(),model.Error);
            Assert.Equal(1,store.Saves);
            Assert.Equal(10,service.Cut(1).Bonuses.Single().Entries.Count);
            Assert.Equal(previous+0.25m*0.30m,mainModel.GradeRows.Single(row=>row.Student.Id==student.Student.Id).TotalValue);
            dialog.Close();
        }
        finally{main.Close();}
    }

    private sealed class Store:IWorkspaceStore
    {
        public int Saves{get;private set;}
        public AcademicWorkspace Load()=>DemoWorkspaceFactory.Create();
        public void Save(AcademicWorkspace value)=>Saves++;
    }
}
