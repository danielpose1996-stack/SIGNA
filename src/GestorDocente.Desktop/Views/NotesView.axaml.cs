using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using GestorDocente.Desktop.Controls;
using GestorDocente.Desktop.ViewModels;
using GestorDocente.Domain;
namespace GestorDocente.Desktop.Views;

public partial class NotesView : UserControl
{
    private MainViewModel? observed;
    private TableColumnLayout? columnLayout;
    public NotesView()
    {
        InitializeComponent();DataContextChanged+=(_,_)=>Attach();GradesTable.SizeChanged+=(_,_)=>columnLayout?.Refresh();
        StudentActionsBar.SizeChanged+=(_,_)=>ArrangeActions();
    }
    private void ArrangeActions()
    {
        SetActionClass("compact",StudentActionsBar.Bounds.Width<1180);
        SetActionClass("tight",StudentActionsBar.Bounds.Width<940);
    }
    private void SetActionClass(string name,bool active)
    {
        if(active){if(!StudentActionsBar.Classes.Contains(name))StudentActionsBar.Classes.Add(name);}
        else StudentActionsBar.Classes.Remove(name);
    }
    private void Attach()
    {
        if(observed is not null)observed.PropertyChanged-=Changed;
        observed=DataContext as MainViewModel;
        if(observed is not null){observed.PropertyChanged+=Changed;BuildColumns();}
    }
    private void Changed(object? sender,PropertyChangedEventArgs e) {if(e.PropertyName==nameof(MainViewModel.Groups))BuildColumns();}
    private void BuildColumns()
    {
        if(observed is null)return;
        GradesTable.Columns.Clear();
        GradesTable.Columns.Add(Text("#","Number",40));
        GradesTable.Columns.Add(Text("Documento","Document",112));
        var name=Text("Nombre completo","FullName",230);name.Header=TablePresentation.NameHeader(observed);GradesTable.Columns.Add(name);
        GradesTable.Columns.Add(new DataGridTemplateColumn{Header=TablePresentation.Header("Detalles"),Width=new(100),CellTemplate=new FuncDataTemplate<GradeRowViewModel>((row,_)=>new Button{Content="Ver detalles",FontSize=11,Padding=new(5,3),Margin=new(3,2),Command=observed.ViewStudentDetailsCommand,CommandParameter=row!.Student})});
        foreach(var group in observed.Service.Cut(observed.SelectedCut).Groups)
        {
        if(group.Mode==EvaluationMode.Direct)
        {
            var id=group.Id;
            var title=$"{group.Name}\n{group.Weight:0.##} %";
            GradesTable.Columns.Add(new DataGridTemplateColumn
            {
                Header=TablePresentation.GradeHeader(title,id,observed,()=>OpenBonus(group.Id)),Width=new(TablePresentation.HeaderWidth(title)),
                CellTemplate=new FuncDataTemplate<GradeRowViewModel>((row,_)=>WithBonus(new GradeEditor{DataContext=row!.Cells[id]},row.GroupResult(group)))
            });
            continue;
        }
        foreach(var activity in group.Activities)
        {
            var id=activity.Id;
            var title=$"{activity.Name}\n{group.Name}{(group.UseWeightedAverage ? $" · {activity.Weight:0.############################} % interno" : "")}";
            GradesTable.Columns.Add(new DataGridTemplateColumn
            {
                Header=TablePresentation.GradeHeader(title,id,observed),
                Width=new(TablePresentation.HeaderWidth(title)),
                CellTemplate=new FuncDataTemplate<GradeRowViewModel>((row,_)=>WithBonus(
                    new GradeEditor{DataContext=row!.Cells[id]},row.ActivityResult(id),showAdjusted:true))
            });
        }
        var averageTitle=$"Promedio{(group.UseWeightedAverage ? " ponderado" : "")} {group.Name}\n{group.Weight:0.##} %";
        GradesTable.Columns.Add(new DataGridTemplateColumn
        {
                Header=TablePresentation.GroupAverageHeader(averageTitle,()=>OpenBonus(group.Id)),
            Width=new(TablePresentation.HeaderWidth(averageTitle)),
            CellTemplate=new FuncDataTemplate<GradeRowViewModel>((row,_)=>
            {
                var result=row!.GroupResult(group);
                var text=new TextBlock{Text=AcademicFormatting.Grade(result.Final),FontSize=12,TextAlignment=TextAlignment.Center,
                    VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Stretch};
                return WithBonus(text,result);
            })
        });
        }
        GradesTable.Columns.Add(TablePresentation.Grade("Nota del\ncorte","TotalValue",105,observed.Appearance));
        GradesTable.Columns.Add(Text("Estado","Completion",100));
        columnLayout=new(GradesTable,observed.Service.Current.Students);
    }
    private static DataGridTemplateColumn Text(string title,string path,double width)=>TablePresentation.Text(title,path,width);
    private void OpenGradeBonusPanel(object? sender,RoutedEventArgs args)=>OpenBonus();
    private async void OpenBonus(string? id=null)
    {
        if(TopLevel.GetTopLevel(this) is MainWindow window)await window.OpenGradeBonusAsync(id);
    }
    private static Control WithBonus(Control content,ActivityGradeResult result,bool showAdjusted=false)
    {
        if(!result.Bonus.HasValue && !result.AverageWithSubactivityBonuses.HasValue)return content;
        var summary=$"Original: {AcademicFormatting.Grade(result.Original)}";
        if(result.AverageWithSubactivityBonuses.HasValue)summary+=$" · Con subactividades: {AcademicFormatting.Grade(result.BeforeBonus)}";
        if(result.Bonus is {} points)summary+=$" · Bonificación: +{points.ToString("0.############################",AcademicFormatting.Culture)}";
        var adjusted=AcademicFormatting.Grade(result.Final);
        summary+=$" · Resultado: {adjusted}";
        var marker=new TextBlock{Text=showAdjusted && result.Final.HasValue ? $"→ {adjusted}" : "+",
            FontWeight=FontWeight.SemiBold,FontSize=showAdjusted ? 11 : 13,Margin=new(3,0,3,0),VerticalAlignment=VerticalAlignment.Center};
        ToolTip.SetTip(marker,summary);AutomationProperties.SetName(marker,summary);
        Grid.SetColumn(marker,1);
        var cell=new Grid{ColumnDefinitions=new("*,Auto"),Children={content,marker}};
        ToolTip.SetTip(cell,summary);
        return cell;
    }
}
