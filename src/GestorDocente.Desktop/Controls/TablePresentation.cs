using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
namespace GestorDocente.Desktop.Controls;

public static class TablePresentation
{
    public static TextBlock Header(string text)
    {
        var header=new TextBlock {Text=text,FontSize=11,LineHeight=15,FontWeight=FontWeight.SemiBold,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
        ToolTip.SetTip(header,text.Replace('\n',' '));return header;
    }
    public static Button NameHeader(ViewModels.MainViewModel model)
    {
        var text=Header("");text.Bind(TextBlock.TextProperty,new Binding(nameof(model.NameHeaderLabel)){Source=model});
        var button=new Button{Content=text,Command=model.SortStudentsCommand,Padding=new(3),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Center};
        button.Classes.Add("quiet");ToolTip.SetTip(button,"Ordenar por nombre: alternar A–Z / Z–A. Solo cambia el orden visual.");
        Avalonia.Automation.AutomationProperties.SetName(button,"Ordenar estudiantes por nombre completo");return button;
    }
    public static Control GradeHeader(string title,string? id,ViewModels.MainViewModel model,Action? openBonus=null)
    {
        var menu = new MenuFlyout();
        if(id is not null)
        {
            menu.Items.Add(new MenuItem { Header = "Pegar notas", Command = model.PasteGradesCommand, CommandParameter = id });
            menu.Items.Add(new MenuItem { Header = "Asignar nota a todos", Command = model.AssignGradeToAllCommand, CommandParameter = id });
        }
        menu.Items.Add(new MenuItem { Header = "Copiar notas", Command = model.CopyGradesCommand, CommandParameter = id });
        if(openBonus is not null)
        {
            var bonus=new MenuItem {Header="Bonificación de notas"};
            bonus.Click+=(_,_)=>openBonus();menu.Items.Add(bonus);
        }
        var button = new Button
        {
            Content = new VectorIcon { Kind = "settings", Width = 16, Height = 16 },
            Flyout = menu,
            MinHeight = 28,
            MinWidth = 32,
            Padding = new(6, 4),
            HorizontalAlignment = HorizontalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        var label = $"Acciones de notas: {title.Replace('\n', ' ')}";
        button.Classes.Add("column-action");
        ToolTip.SetTip(button, label);
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        return new StackPanel { Spacing = 2, Children = { Header(title), button } };
    }
    public static TextBlock GroupAverageHeader(string title,Action openBonus)
    {
        var header=Header(title);
        var bonus=new MenuItem {Header="Bonificación de notas"};
        bonus.Click+=(_,_)=>openBonus();
        header.ContextMenu=new ContextMenu {Items={bonus}};
        header.Focusable=true;
        ToolTip.SetTip(header,$"{title.Replace('\n',' ')} · Clic derecho o Mayús+F10 para bonificaciones");
        Avalonia.Automation.AutomationProperties.SetName(header,$"{title.Replace('\n',' ')}. Menú contextual de bonificación.");
        return header;
    }
    public static DataGridTemplateColumn Text(string title,string path,double width)=>new() {
        Header=Header(title),Width=new(width),
        CellTemplate=new FuncDataTemplate<object>((_,_)=> {
            var text=new TextBlock {FontSize=12,Margin=new(4,2),MinHeight=28,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Stretch,
                TextAlignment=path=="FullName" ? TextAlignment.Left : TextAlignment.Center,TextWrapping=TextWrapping.Wrap};
            text.Bind(TextBlock.TextProperty,new Binding(path));text.Bind(ToolTip.TipProperty,new Binding(path));
            if(path=="Status")text.Bind(TextBlock.ForegroundProperty,new Binding("StatusTone"));
            if(path!="Completion")return text;

            text.MinHeight=0;
            text.Margin=default;
            var badge=new Border
            {
                Child=text,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                Classes={"grade-status"}
            };
            return badge;
        })
    };
    public static DataGridTemplateColumn Grade(string title,string path,double width,ViewModels.AppearanceViewModel appearance)=>new()
    {
        Header=Header(title),Width=new(width),
        CellTemplate=new FuncDataTemplate<object>((_,_)=>
        {
            var result=new ResultGrade();result.Bind(ResultGrade.ValueProperty,new Binding(path));
            result.Bind(ResultGrade.ColorizeProperty,new Binding(nameof(ViewModels.AppearanceViewModel.CurrentColorGrades)){Source=appearance});
            return result;
        })
    };
    public static double HeaderWidth(string text,double minimum=110,double maximum=220)=>
        Math.Clamp(MeasureWidth(text.Split('\n'),11)+24,minimum,maximum);
    public static DataGridTemplateColumn CompletedGrade(string title,int cut,ViewModels.AppearanceViewModel appearance)=>new()
    {
        Header=Header(title),Width=new(Math.Max(110,HeaderWidth(title))),
        CellTemplate=new FuncDataTemplate<object>((_,_)=>
        {
            var stack=new StackPanel{Spacing=0,VerticalAlignment=VerticalAlignment.Center,Margin=new(2)};
            var grade=new ResultGrade();grade.Bind(ResultGrade.ValueProperty,new Binding($"CutValues[{cut}]"));
            grade.Bind(ResultGrade.ColorizeProperty,new Binding(nameof(ViewModels.AppearanceViewModel.CurrentColorGrades)){Source=appearance});
            var pending=new TextBlock{Text="Pendiente",FontSize=10,TextAlignment=TextAlignment.Center,Foreground=Brushes.SlateGray};
            pending.Bind(Control.IsVisibleProperty,new Binding($"!CutCompletion[{cut}]"));
            stack.Bind(ToolTip.TipProperty,new Binding($"CutGrades[{cut}]"));stack.Children.Add(grade);stack.Children.Add(pending);return stack;
        })
    };
    internal static double MeasureWidth(IEnumerable<string> values,double fontSize)
    {
        // Se mide al cambiar de materia/esquema, nunca en cada pulsación del buscador.
        var measure=new TextBlock{FontSize=fontSize};var width=0d;
        foreach(var value in values.OrderByDescending(v=>v.Length).Take(20))
        {
            measure.Text=value;measure.Measure(Size.Infinity);width=Math.Max(width,measure.DesiredSize.Width);
        }
        return width;
    }
}
