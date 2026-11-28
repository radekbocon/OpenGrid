using System.Collections;
using System.ComponentModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenGrid.Models;

namespace OpenGrid.ViewModels;

/// <summary>
/// One colour stop in an RPM gradient: a colour and the redline percentage
/// where the gradient reaches it.
/// </summary>
public partial class RpmGradientStopViewModel : ObservableObject, INotifyDataErrorInfo
{
    private readonly Action _onChanged;
    private readonly Action<RpmGradientStopViewModel> _onRemove;
    private readonly Action<RpmGradientStopViewModel> _onDuplicate;
    private readonly Dictionary<string, string> _errors = [];

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    public bool HasErrors => _errors.Count > 0;

    public IEnumerable GetErrors(string? propertyName) =>
        propertyName is not null && _errors.TryGetValue(propertyName, out var error)
            ? new[] { error }
            : Array.Empty<string>();

    public RpmGradientStopViewModel(
        RpmGradientStop stop,
        Action onChanged,
        Action<RpmGradientStopViewModel> onRemove,
        Action<RpmGradientStopViewModel> onDuplicate)
    {
        _onChanged = onChanged;
        _onRemove = onRemove;
        _onDuplicate = onDuplicate;

        _thresholdPercentText = Math.Clamp(
            stop.ThresholdPercent,
            RpmGradientStop.MinThresholdPercent,
            RpmGradientStop.MaxThresholdPercent).ToString();
        _color = new Color(stop.Color.A, stop.Color.R, stop.Color.G, stop.Color.B);
    }

    [ObservableProperty]
    private int _index;

    [ObservableProperty]
    private string _thresholdPercentText;

    [ObservableProperty]
    private Color _color;

    public int ThresholdPercent => ParseInt(
        ThresholdPercentText,
        RpmGradientStop.MinThresholdPercent,
        RpmGradientStop.MaxThresholdPercent);

    public RpmGradientStop ToModel() => new(ThresholdPercent, Color);

    partial void OnThresholdPercentTextChanged(string value)
    {
        if (int.TryParse(value, out var percent) &&
            percent is >= RpmGradientStop.MinThresholdPercent and <= RpmGradientStop.MaxThresholdPercent)
        {
            SetError(nameof(ThresholdPercentText), null);
        }
        else
        {
            SetError(
                nameof(ThresholdPercentText),
                $"Enter a whole number between {RpmGradientStop.MinThresholdPercent} and {RpmGradientStop.MaxThresholdPercent}");
        }

        _onChanged();
    }

    partial void OnColorChanged(Color value) => _onChanged();

    [RelayCommand]
    private void Remove() => _onRemove(this);

    [RelayCommand]
    private void Duplicate() => _onDuplicate(this);

    private static int ParseInt(string? value, int min, int max) =>
        int.TryParse(value, out var parsed) ? Math.Clamp(parsed, min, max) : min;

    private void SetError(string propertyName, string? error)
    {
        if (error is null)
        {
            if (_errors.Remove(propertyName))
            {
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
            }

            return;
        }

        if (_errors.TryGetValue(propertyName, out var current) && current == error)
        {
            return;
        }

        _errors[propertyName] = error;
        ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
    }
}
