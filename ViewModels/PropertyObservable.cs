using System;
using System.ComponentModel;
using System.Reactive.Linq;

namespace KrossPlot.ViewModels;

/// <summary>
/// Мост между CommunityToolkit.Mvvm и Rx.NET: изменения свойства модели как поток значений.
/// Первое значение приходит сразу при подписке, дальше — при каждом PropertyChanged этого свойства.
/// </summary>
public static class PropertyObservable
{
    public static IObservable<T> WhenChanged<T>(this INotifyPropertyChanged source, string propertyName, Func<T> getValue) =>
        Observable.FromEventPattern<PropertyChangedEventHandler, PropertyChangedEventArgs>(
                h => source.PropertyChanged += h,
                h => source.PropertyChanged -= h)
            .Where(e => e.EventArgs.PropertyName == propertyName)
            .Select(_ => getValue())
            .StartWith(getValue());
}
