using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenGrid.Models;

namespace OpenGrid.ViewModels;

/// <summary>
/// One complete RPM LED segment: an exact colour for every LED, the redline
/// percentage that activates it, and an optional flash with its timing.
/// </summary>
public partial class RpmLedSegmentViewModel : ObservableObject, INotifyDataErrorInfo
{
    private readonly Action _onChanged;
    private readonly Action<RpmLedSegmentViewModel> _onRemove;
    private readonly Action<RpmLedSegmentViewModel> _onDuplicate;
    private readonly Dictionary<string, string> _errors = [];
    private int _flickerMs;

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    public bool HasErrors => _errors.Count > 0;

    public IEnumerable GetErrors(string? propertyName) =>
        propertyName is not null && _errors.TryGetValue(propertyName, out var error)
            ? new[] { error }
            : Array.Empty<string>();

    public RpmLedSegmentViewModel(
        RpmLedSegment segment,
        int frameLength,
        Action onChanged,
        Action<RpmLedSegmentViewModel> onRemove,
        Action<RpmLedSegmentViewModel> onDuplicate)
    {
        _onChanged = onChanged;
        _onRemove = onRemove;
        _onDuplicate = onDuplicate;

        _thresholdPercentText = Math.Clamp(segment.ThresholdPercent, 1, 100).ToString();
        _flicker = segment.Flicker;
        _flickerMs = Math.Clamp(
            segment.FlickerMs,
            RpmLedSegment.MinFlickerMs,
            RpmLedSegment.MaxFlickerMs);
        _flickerTimeText = _flickerMs.ToString();

        for (var i = 0; i < frameLength; i++)
        {
            Leds.Add(new RpmLedCellViewModel(
                i + 1,
                i < segment.Leds.Count ? segment.Leds[i] : RpmLedSegment.OffLed,
                _onChanged));
        }
    }

    [ObservableProperty]
    private int _index;

    [ObservableProperty]
    private string _thresholdPercentText;

    [ObservableProperty]
    private bool _flicker;

    [ObservableProperty]
    private string _flickerTimeText;

    public ObservableCollection<RpmLedCellViewModel> Leds { get; } = [];

    public int ThresholdPercent => ParseInt(ThresholdPercentText, 1, 100);

    public int FlickerMs => _flickerMs;

    public RpmLedSegment ToModel() => new(
        Leds.Select(x => x.Color).ToList(),
        ThresholdPercent,
        Flicker,
        FlickerMs);

    public void Resize(int frameLength)
    {
        while (Leds.Count < frameLength)
        {
            Leds.Add(new RpmLedCellViewModel(Leds.Count + 1, RpmLedSegment.OffLed, _onChanged));
        }

        if (Leds.Count > frameLength)
        {
            while (Leds.Count > frameLength)
            {
                Leds.RemoveAt(Leds.Count - 1);
            }
        }
    }

    partial void OnThresholdPercentTextChanged(string value) => _onChanged();

    partial void OnFlickerChanged(bool value) => _onChanged();

    partial void OnFlickerTimeTextChanged(string value)
    {
        if (int.TryParse(value, out var milliseconds) &&
            milliseconds is >= RpmLedSegment.MinFlickerMs and <= RpmLedSegment.MaxFlickerMs)
        {
            _flickerMs = milliseconds;
            SetError(nameof(FlickerTimeText), null);
            _onChanged();
            return;
        }

        SetError(
            nameof(FlickerTimeText),
            $"Enter a whole number between {RpmLedSegment.MinFlickerMs} and {RpmLedSegment.MaxFlickerMs} ms");
    }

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
