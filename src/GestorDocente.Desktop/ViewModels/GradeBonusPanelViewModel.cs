using GestorDocente.Application;
using GestorDocente.Domain;

namespace GestorDocente.Desktop.ViewModels;

public sealed class GradeBonusActivity(string id,string name,bool isSubactivity=false) : ObservableObject
{
    private bool hasDraft,hasErrors;
    public string Id{get;}=id;
    public string Name{get;}=name;
    public bool IsSubactivity{get;}=isSubactivity;
    public bool HasErrors=>hasErrors;
    public string ListLabel=>$"{(IsSubactivity ? "↳ " : "")}{Name}{(hasErrors ? " ⚠" : hasDraft ? " *" : "")}";
    public string Hint=>hasErrors ? "Revisa los puntos de esta actividad." : hasDraft ? "Cambios pendientes de guardar." : Name;

    internal void UpdateState(bool pending,bool invalid)
    {
        if(hasDraft==pending && hasErrors==invalid)return;
        hasDraft=pending;hasErrors=invalid;
        Raise(nameof(ListLabel));Raise(nameof(Hint));
    }
}

public sealed class GradeBonusPanelViewModel : ObservableObject
{
    private readonly WorkspaceService service;
    private readonly int cut;
    private readonly Dictionary<string,GradeBonusViewModel> editors=[];
    private AcademicWorkspace source;
    private GradeBonusActivity? selectedActivity;
    private GradeBonusViewModel? editor;
    private bool saving;
    private string status="",error="";

    public string Context{get;}
    public IReadOnlyList<GradeBonusActivity> Activities{get;}
    public GradeBonusViewModel? Editor=>editor;
    public bool HasActivities=>Activities.Count>0;
    public bool CanChooseActivity=>HasActivities && !IsSaving;
    public bool CanDiscardDraft=>editor?.HasDraft==true && !IsSaving;
    public bool CanSave=>HasDraft && !IsSaving && !service.Cut(cut).IsLocked && editors.Values.All(item=>item.IsValid);
    public bool IsSaving
    {
        get=>saving;
        private set
        {
            if(!Set(ref saving,value))return;
            foreach(var item in editors.Values)item.SetSaving(value);
            RefreshDraftState();
        }
    }
    public bool HasDraft=>editors.Values.Any(item=>item.HasDraft);
    public string DraftSummary=>$"{editors.Values.Count(item=>item.HasDraft)} actividades con cambios pendientes.";
    public string ValidationMessage=>editors.Values.All(item=>item.IsValid) ? "" :
        "Revisa los puntos de " + string.Join(", ",Activities.Where(item=>item.HasErrors).Select(item=>item.Name)) + ".";
    public string Status{get=>status;private set=>Set(ref status,value);}
    public string Error{get=>error;private set=>Set(ref error,value);}
    public GradeBonusActivity? SelectedActivity
    {
        get=>selectedActivity;
        set
        {
            if(value is null || !CanChooseActivity || !Set(ref selectedActivity,value))return;
            Status="";
            SelectEditor();
        }
    }

    public GradeBonusPanelViewModel(WorkspaceService service,int cut,string? initialActivityId=null)
    {
        this.service=service;
        this.cut=cut;
        source=service.Current;
        var data=service.Cut(cut);
        Context=$"{service.Current.CourseName} · {data.Label}";
        Activities=data.Groups.SelectMany(group=>group.Activities
            .Select(activity=>new GradeBonusActivity(activity.Id,activity.Name,isSubactivity:true))
            .Prepend(new GradeBonusActivity(group.Id,group.Name))).ToArray();
        SelectedActivity=Activities.FirstOrDefault(activity=>activity.Id==initialActivityId) ?? Activities.FirstOrDefault();
    }

    public void DiscardDraft()
    {
        if(!CanDiscardDraft)return;
        editor!.DraftChanged-=EditorChanged;
        editors.Remove(selectedActivity!.Id);
        Error="";
        SelectEditor();
        Status="Cambios de esta actividad descartados.";
    }

    public async Task SaveAsync()
    {
        if(!CanSave)return;
        Error="";Status="";IsSaving=true;
        try
        {
            var changes=editors.Values.Where(item=>item.HasDraft).Select(item=>item.CreateDraft()).ToArray();
            await service.SaveGradeBonusBatchAsync(cut,changes,source);
            ReloadCommitted();
            Status="Bonificaciones guardadas.";
        }
        catch(Exception ex)
        {
            if(ex is AcademicRefreshException)
            {
                ReloadCommitted();
                Error="Las bonificaciones se guardaron, pero falló el refresco. Cierra y pulsa Actualizar.";
            }
            else Error=ex is AcademicValidationException ? ex.Message :
                $"No se guardaron las bonificaciones ({SafeErrorCode.From(ex)}). Puedes reintentar.";
        }
        finally{IsSaving=false;}
    }

    private void ReloadCommitted()
    {
        foreach(var item in editors.Values)item.DraftChanged-=EditorChanged;
        editors.Clear();
        source=service.Current;
        SelectEditor();
    }

    private void SelectEditor()
    {
        var id=selectedActivity!.Id;
        if(!editors.TryGetValue(id,out editor))
        {
            editor=new GradeBonusViewModel(service,cut,id);
            editor.SetSaving(IsSaving);
            editor.DraftChanged+=EditorChanged;
            editors.Add(id,editor);
        }
        editor.RefreshPreview(PreviewIndex());
        Raise(nameof(Editor));
        RefreshDraftState();
    }

    private AcademicCutReadIndex PreviewIndex()
    {
        var preview=source.Cuts.Single(item=>item.Number==cut);
        var changes=editors.Values.Where(item=>item.HasDraft && item.IsValid).Select(item=>item.CreateDraft()).ToArray();
        if(changes.Length>0)
        {
            preview=WorkspaceService.Clone(preview);
            foreach(var change in changes)
            {
                preview.Bonuses.RemoveAll(item=>item.TargetId==change.TargetId);
                preview.Bonuses.Add(change);
            }
        }
        return new(preview);
    }

    private void EditorChanged()
    {
        Status="";
        RefreshDraftState();
    }

    private void RefreshDraftState()
    {
        foreach(var activity in Activities)
        {
            editors.TryGetValue(activity.Id,out var draft);
            activity.UpdateState(draft?.HasDraft==true,draft?.IsValid==false);
        }
        Raise(nameof(CanChooseActivity));
        Raise(nameof(CanDiscardDraft));
        Raise(nameof(CanSave));
        Raise(nameof(HasDraft));
        Raise(nameof(DraftSummary));
        Raise(nameof(ValidationMessage));
    }
}
