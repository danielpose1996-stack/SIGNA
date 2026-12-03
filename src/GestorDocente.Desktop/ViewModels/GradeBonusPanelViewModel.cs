using System.ComponentModel;
using GestorDocente.Application;

namespace GestorDocente.Desktop.ViewModels;

public sealed record GradeBonusActivity(string Id,string Name,bool IsSubactivity=false)
{
    public string ListLabel=>IsSubactivity ? $"↳ {Name}" : Name;
}

public sealed class GradeBonusPanelViewModel : ObservableObject
{
    private readonly WorkspaceService service;
    private readonly int cut;
    private GradeBonusActivity? selectedActivity;
    private GradeBonusViewModel? editor;
    private string status="";

    public string Context{get;}
    public IReadOnlyList<GradeBonusActivity> Activities{get;}
    public GradeBonusViewModel? Editor=>editor;
    public bool HasActivities=>Activities.Count>0;
    public bool CanChooseActivity=>HasActivities && !HasDraft && !IsSaving;
    public bool CanDiscardDraft=>HasDraft && !IsSaving;
    public bool IsSaving=>editor?.IsSaving==true;
    public bool HasDraft=>editor?.HasDraft==true;
    public string Status{get=>status;private set=>Set(ref status,value);}
    public GradeBonusActivity? SelectedActivity
    {
        get=>selectedActivity;
        set
        {
            if(value is null || !CanChooseActivity || !Set(ref selectedActivity,value))return;
            Status="";
            ReloadEditor();
        }
    }

    public GradeBonusPanelViewModel(WorkspaceService service,int cut,string? initialActivityId=null)
    {
        this.service=service;
        this.cut=cut;
        var data=service.Cut(cut);
        Context=$"{service.Current.CourseName} · {data.Label}";
        Activities=data.Groups.SelectMany(group=>group.Activities
            .Select(activity=>new GradeBonusActivity(activity.Id,activity.Name,IsSubactivity:true))
            .Prepend(new GradeBonusActivity(group.Id,group.Name))).ToArray();
        SelectedActivity=Activities.FirstOrDefault(activity=>activity.Id==initialActivityId) ?? Activities.FirstOrDefault();
    }

    public void DiscardDraft()
    {
        if(!CanDiscardDraft)return;
        ReloadEditor();
        Status="Cambios descartados.";
    }

    public async Task SaveAsync()
    {
        if(editor is null || !await editor.SaveAsync())return;
        ReloadEditor();
        Status="Bonificación guardada.";
    }

    private void ReloadEditor()
    {
        if(editor is not null)editor.PropertyChanged-=EditorChanged;
        editor=new GradeBonusViewModel(service,cut,selectedActivity!.Id);
        editor.PropertyChanged+=EditorChanged;
        Raise(nameof(Editor));
        RefreshDraftState();
    }

    private void EditorChanged(object? sender,PropertyChangedEventArgs args)
    {
        if(args.PropertyName is nameof(GradeBonusViewModel.HasDraft) or nameof(GradeBonusViewModel.IsSaving))
        {
            if(HasDraft)Status="";
            RefreshDraftState();
        }
    }

    private void RefreshDraftState()
    {
        Raise(nameof(CanChooseActivity));
        Raise(nameof(CanDiscardDraft));
        Raise(nameof(HasDraft));
        Raise(nameof(IsSaving));
    }
}
