using GestorDocente.Application;
using GestorDocente.Domain;

namespace GestorDocente.Desktop.ViewModels;

public sealed class GradeBonusRow : ObservableObject
{
    private string input;
    private bool enabled,canEdit;
    private ActivityGradeResult result;
    public Student Student{get;}
    public string Name=>Student.Document.Length==0 ? Student.FullName : $"{Student.FullName} · {Student.Document}";
    public decimal? Original=>result.Original;
    public string OriginalText=>AcademicFormatting.Grade(Original);
    public bool HasSubactivityBonuses=>result.AverageWithSubactivityBonuses.HasValue;
    public string IntermediateText=>$"Con subactividades: {AcademicFormatting.Grade(result.BeforeBonus)}";
    public decimal? Value=>TryParse(Input,out var result) ? result : null;
    public bool IsValid=>string.IsNullOrWhiteSpace(Input) || Value.HasValue;
    public string Validation=>IsValid ? "" : "Usa un valor entre 0 y 5.";
    public string FinalText=>IsValid ? AcademicFormatting.Grade((result with {Bonus=enabled ? Value : null}).Final) : "—";
    public bool CanEdit{get=>canEdit;private set=>Set(ref canEdit,value);}
    public string Input
    {
        get=>input;
        set
        {
            if(!CanEdit)return;
            if(!Set(ref input,value))return;
            Raise(nameof(FinalText));Raise(nameof(IsValid));Raise(nameof(Validation));
            InputChanged?.Invoke(this);
        }
    }
    public event Action<GradeBonusRow>? InputChanged;

    public GradeBonusRow(Student student,ActivityGradeResult result,decimal? points)
    {
        Student=student;this.result=result;input=points?.ToString("0.############################",AcademicFormatting.Culture) ?? "";
    }
    public void SetState(bool active,bool edit)
    {
        CanEdit=edit;
        if(enabled==active)return;
        enabled=active;Raise(nameof(FinalText));
    }
    public void UpdateResult(ActivityGradeResult value)
    {
        if(result==value)return;
        result=value;
        Raise(nameof(OriginalText));Raise(nameof(HasSubactivityBonuses));Raise(nameof(IntermediateText));Raise(nameof(FinalText));
    }
    public static bool TryParse(string text,out decimal value)=>AcademicFormatting.TryDecimal(text,out value) && value is >=0 and <=5;
}

public sealed class GradeBonusViewModel : ObservableObject
{
    private readonly WorkspaceService service;
    private readonly EvaluationGroup group;
    private readonly int cut;
    private readonly string targetId;
    private readonly GradeBonusRow[] rows;
    private readonly HashSet<GradeBonusRow> invalid=[];
    private bool enabled,saving,batchEdit,hasDraft;
    private string groupInput="",search="";

    public string ActivityName{get;}
    public string TargetDescription{get;}
    public string GroupScope=>$"{rows.Length} estudiantes en esta materia. El valor grupal reemplaza sus puntos en el borrador.";
    public bool IsLocked=>service.Cut(cut).IsLocked;
    public bool CanConfigure=>!IsLocked && !IsSaving;
    public bool CanEditRows=>CanConfigure && Enabled;
    public bool CanSave=>CanConfigure && HasDraft && invalid.Count==0;
    public bool IsValid=>invalid.Count==0;
    public bool HasDraft
    {
        get=>hasDraft;
        private set{if(Set(ref hasDraft,value))Raise(nameof(CanSave));}
    }
    public bool IsSaving{get=>saving;private set{if(Set(ref saving,value))UpdateState();}}
    public bool Enabled{get=>enabled;set{if(CanConfigure && Set(ref enabled,value)){HasDraft=true;UpdateState();DraftChanged?.Invoke();}}}
    public string GroupInput{get=>groupInput;set{if(Set(ref groupInput,value))ApplyToGroupCommand.Refresh();}}
    public string Search{get=>search;set{if(Set(ref search,value))Raise(nameof(VisibleRows));}}
    public IEnumerable<GradeBonusRow> VisibleRows=>string.IsNullOrWhiteSpace(Search) ? rows : rows.Where(row=>row.Name.Contains(Search.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
    public RelayCommand ApplyToGroupCommand{get;}
    public RelayCommand ClearGroupCommand{get;}
    public event Action? DraftChanged;

    public GradeBonusViewModel(WorkspaceService service,int cut,string targetId)
    {
        this.service=service;this.cut=cut;this.targetId=targetId;
        var data=service.Cut(cut);
        group=data.Groups.Single(g=>g.Id==targetId || g.Activities.Any(activity=>activity.Id==targetId));
        var isSubactivity=group.Id!=targetId;
        ActivityName=isSubactivity ? group.Activities.Single(activity=>activity.Id==targetId).Name : group.Name;
        TargetDescription=isSubactivity ? $"Bonificación por subactividad · {group.Name}" : "Bonificación por actividad";
        var bonus=data.Bonuses.SingleOrDefault(item=>item.TargetId==targetId);
        enabled=bonus?.Enabled ?? false;
        var assigned=bonus?.Entries.ToDictionary(entry=>entry.StudentId,entry=>(decimal?)entry.Points);
        var index=new AcademicCutReadIndex(data);
        rows=service.Current.Students.OrderBy(student=>student.FullName, StringComparer.CurrentCultureIgnoreCase)
            .Select(student=>new GradeBonusRow(student,ResultFor(index,student.Id),assigned?.GetValueOrDefault(student.Id))).ToArray();
        foreach(var row in rows)row.InputChanged+=OnInputChanged;
        ApplyToGroupCommand=new(_=>SetGroupInput(GroupInput.Trim()),parameter=>CanEditRows && rows.Length>0 && GradeBonusRow.TryParse(GroupInput,out _));
        ClearGroupCommand=new(_=>SetGroupInput(""),_=>CanEditRows && rows.Length>0);
        UpdateState();
    }

    private void OnInputChanged(GradeBonusRow row)
    {
        if(batchEdit)return;
        if(row.IsValid)invalid.Remove(row);else invalid.Add(row);
        HasDraft=true;
        Raise(nameof(CanSave));Raise(nameof(IsValid));DraftChanged?.Invoke();
    }
    private void SetGroupInput(string input)
    {
        batchEdit=true;
        try{foreach(var row in rows)row.Input=input;}
        finally{batchEdit=false;}
        invalid.Clear();HasDraft=true;Raise(nameof(CanSave));Raise(nameof(IsValid));DraftChanged?.Invoke();
    }
    private void UpdateState()
    {
        var canEdit=CanEditRows;
        foreach(var row in rows)row.SetState(Enabled,canEdit);
        Raise(nameof(CanConfigure));Raise(nameof(CanEditRows));Raise(nameof(CanSave));
        ApplyToGroupCommand.Refresh();ClearGroupCommand.Refresh();
    }
    internal ActivityBonus CreateDraft()=>new(targetId,Enabled,
        rows.Where(row=>row.Value.HasValue).Select(row=>new StudentBonus(row.Student.Id,row.Value!.Value)).ToList());

    internal void SetSaving(bool value)=>IsSaving=value;

    internal void RefreshPreview(AcademicCutReadIndex index)
    {
        foreach(var row in rows)row.UpdateResult(ResultFor(index,row.Student.Id));
    }

    private ActivityGradeResult ResultFor(AcademicCutReadIndex index,string studentId)=>group.Id==targetId
        ? index.GroupResult(group,studentId) : index.ActivityResult(studentId,targetId);
}
