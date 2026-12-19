using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace TraversePro;

/// <summary>A minimal ICommand, so the view model needs nothing beyond WPF.</summary>
internal sealed class DelegateCommand(Action execute, Func<bool> canExecute = null) : ICommand
{
    public event EventHandler CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
    public bool CanExecute(object parameter) => canExecute?.Invoke() ?? true;
    public void Execute(object parameter) => execute();
}

/// <summary>One editable row of the field book.</summary>
public sealed class StationRow : INotifyPropertyChanged
{
    private string _name = "", _angle = "", _distance = "";
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Angle { get => _angle; set => Set(ref _angle, value); }
    public string Distance { get => _distance; set => Set(ref _distance, value); }

    public event PropertyChangedEventHandler PropertyChanged;
    private void Set(ref string field, string value, [CallerMemberName] string name = null)
    {
        if (field == value) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>One line of the adjusted coordinates table.</summary>
public sealed record ResultRow(string Station, string Easting, string Northing, string SigmaE, string SigmaN, string Ellipse);
