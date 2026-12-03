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
            var panel=Assert.IsType<GradeBonusPanelViewModel>(dialog.DataContext);
            var model=Assert.IsType<GradeBonusViewModel>(panel.Editor);
            Assert.Equal("Talleres",model.ActivityName);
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

    [AvaloniaFact]
    public async Task Notes_button_lists_the_cut_activities_and_keeps_the_panel_open_when_saving()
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
            var button=notes.FindControl<Button>("GradeBonusButton")!;
            Assert.True(button.IsVisible);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var dialog=Assert.Single(main.OwnedWindows.OfType<GradeBonusWindow>());
            var panel=Assert.IsType<GradeBonusPanelViewModel>(dialog.DataContext);
            var list=dialog.FindControl<ListBox>("GradeBonusActivities")!;
            Assert.Same(panel.Activities,list.ItemsSource);
            Assert.Equal(service.Cut(1).Groups.SelectMany(group=>group.Activities.Select(activity=>activity.Name).Prepend(group.Name)),
                panel.Activities.Select(activity=>activity.Name));
            var first=panel.SelectedActivity!;
            var second=panel.Activities.First(activity=>activity.IsSubactivity);

            list.SelectedItem=second;
            Assert.Equal(second.Name,panel.Editor!.ActivityName);
            Assert.Equal("Bonificación por subactividad · Talleres",panel.Editor.TargetDescription);
            var student=panel.Editor.VisibleRows.First().Student;
            var before=mainModel.GradeRows.Single(row=>row.Student.Id==student.Id);
            panel.Editor.Enabled=true;
            Assert.False(panel.CanChooseActivity);
            panel.SelectedActivity=first;
            Assert.Same(second,panel.SelectedActivity);
            panel.DiscardDraft();
            Assert.True(panel.CanChooseActivity);
            Assert.False(panel.Editor!.Enabled);
            Assert.Equal(0,store.Saves);

            panel.Editor.Enabled=true;
            panel.Editor.VisibleRows.First().Input="0,5";
            await panel.SaveAsync();
            Assert.True(dialog.IsVisible);
            Assert.Same(second,panel.SelectedActivity);
            Assert.True(panel.CanChooseActivity);
            Assert.Equal(second.Id,Assert.Single(service.Cut(1).Bonuses).TargetId);
            Assert.Equal(1,store.Saves);
            var after=mainModel.GradeRows.Single(row=>row.Student.Id==student.Id);
            Assert.Equal(before.Cells[second.Id].Input,after.Cells[second.Id].Input);
            Assert.Equal(before.ActivityResult(second.Id).Original+0.5m,after.ActivityResult(second.Id).Final);
            Assert.Equal(before.TotalValue!.Value+0.05m,after.TotalValue!.Value,precision:12);

            list.SelectedItem=first;
            var groupRow=panel.Editor!.VisibleRows.Single(row=>row.Student.Id==student.Id);
            Assert.True(groupRow.HasSubactivityBonuses);
            Assert.Equal(after.GroupTotals[first.Id],groupRow.FinalText);
            dialog.Close();
        }
        finally{main.Close();}
    }

    [Fact]
    public void Panel_allows_reading_locked_activities_and_handles_empty_cuts()
    {
        var workspace=DemoWorkspaceFactory.Create();
        workspace.Cuts[0].IsLocked=true;
        workspace.Cuts[1].Groups.Clear();
        workspace.Cuts[1].Grades.Clear();
        var service=new WorkspaceService(new Store(workspace));

        var locked=new GradeBonusPanelViewModel(service,1);
        Assert.True(locked.CanChooseActivity);
        Assert.True(locked.Editor!.IsLocked);
        locked.Editor.Enabled=true;
        Assert.False(locked.Editor.HasDraft);
        Assert.False(locked.Editor.CanSave);
        locked.SelectedActivity=locked.Activities.First(activity=>activity.IsSubactivity);
        Assert.True(locked.Editor!.IsLocked);
        Assert.False(locked.Editor.CanConfigure);

        var empty=new GradeBonusPanelViewModel(service,2);
        Assert.Empty(empty.Activities);
        Assert.Null(empty.Editor);
        Assert.False(empty.CanChooseActivity);
    }

    private sealed class Store(AcademicWorkspace? workspace=null):IWorkspaceStore
    {
        public int Saves{get;private set;}
        public AcademicWorkspace Load()=>workspace ?? DemoWorkspaceFactory.Create();
        public void Save(AcademicWorkspace value)=>Saves++;
    }
}
