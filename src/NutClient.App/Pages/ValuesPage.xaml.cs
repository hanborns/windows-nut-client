using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace NutClient.App.Pages;

public sealed partial class Variable(string key, string name, string value) : INotifyPropertyChanged
{
    public string Key { get; } = key;
    public string Name { get; } = name;
    public string Value { get; private set; } = value;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Set(string value)
    {
        if (value == Value) return;
        Value = value;
        PropertyChanged?.Invoke(this, new(nameof(Value)));
    }
}

public sealed partial class ValuesPage : Page
{
    private readonly ObservableCollection<Variable> _items = [];

    public ValuesPage()
    {
        InitializeComponent();
        List.ItemsSource = _items;
        Loaded += (_, _) =>
        {
            App.Current.State.Changed += Refresh;
            Refresh();
        };
        Unloaded += (_, _) => App.Current.State.Changed -= Refresh;
    }

    /// <summary>Changes the list in place so that it neither flickers nor loses the scroll position.</summary>
    private void Refresh()
    {
        var state = App.Current.State;
        var several = state.Snapshot.Ups.Count > 1;
        var wanted = (state.ServiceAvailable ? state.Snapshot.Ups : [])
            .SelectMany(u => u.Variables.OrderBy(v => v.Key, StringComparer.Ordinal)
                .Select(v => (Key: $"{u.Id}/{v.Key}", Name: several ? $"{u.UpsName}: {v.Key}" : v.Key, v.Value)))
            .Where(v => v.Name.Contains(Filter.Text, StringComparison.OrdinalIgnoreCase)
                || v.Value.Contains(Filter.Text, StringComparison.OrdinalIgnoreCase))
            .ToList();

        for (var i = 0; i < wanted.Count; i++)
        {
            var (key, name, value) = wanted[i];
            while (i < _items.Count && _items[i].Key != key && !wanted.Skip(i).Any(w => w.Key == _items[i].Key)) _items.RemoveAt(i);
            if (i < _items.Count && _items[i].Key == key) _items[i].Set(value);
            else _items.Insert(i, new Variable(key, name, value));
        }
        while (_items.Count > wanted.Count) _items.RemoveAt(_items.Count - 1);
        EmptyText.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFilterChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => Refresh();
}
