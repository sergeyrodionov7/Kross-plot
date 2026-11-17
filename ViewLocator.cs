using System;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using KrossPlot.ViewModels;

namespace KrossPlot;

/// <summary>
/// По модели представления находит и создаёт соответствующее ей представление (окно или контрол).
/// </summary>
[RequiresUnreferencedCode(
    "Default implementation of ViewLocator involves reflection which may be trimmed away.",
    Url = "https://docs.avaloniaui.net/docs/concepts/view-locator")]
public class ViewLocator : IDataTemplate
{
    /// <summary>Создаёт представление по имени модели: «…ViewModels.XxxViewModel» → «…Views.XxxView». Не нашлось — текст «Not Found».</summary>
    public Control? Build(object? param)
    {
        if (param is null)
            return null;
        
        var name = param.GetType().FullName!.Replace("ViewModel", "View", StringComparison.Ordinal);
        var type = Type.GetType(name);

        if (type != null)
        {
            return (Control)Activator.CreateInstance(type)!;
        }
        
        return new TextBlock { Text = "Not Found: " + name };
    }

    /// <summary>Этот шаблон годится для любых моделей представления приложения.</summary>
    public bool Match(object? data)
    {
        return data is ViewModelBase;
    }
}
