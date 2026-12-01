using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenGrid.Models;

namespace OpenGrid.ViewModels;

/// <summary>
/// RPM gradient effect: colours are interpolated between stops placed at
/// percentages of the car's redline. Lit LEDs grow with revs and all share
/// the colour reached at the current redline percentage.
/// </summary>
public sealed partial class RpmGradientLedEffectViewModel : LedEffectViewModel, INotifyDataErrorInfo
{
    private readonly Dictionary<string, string> _errors = [];
    private int _flickerMs;

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    public bool HasErrors => _errors.Count > 0;

    public IEnumerable GetErrors(string? propertyName) =>
        propertyName is not null && _errors.TryGetValue(propertyName, out var error)
            ? new[] { error }
            : Array.Empty<string>();

    public ObservableCollection<RpmGradientStopViewModel> Stops { get; } = [];

    [ObservableProperty]
    private string _flickerThresholdPercentText;

    [ObservableProperty]
    private bool _flicker;

    [ObservableProperty]
    private string _flickerTimeText;

    public int FlickerThresholdPercent => ParseInt(
        FlickerThresholdPercentText,
        RpmGradientStop.MinThresholdPercent,
        RpmGradientStop.MaxThresholdPercent);

    public int FlickerMs => _flickerMs;

    public RpmGradientLedEffectViewModel(
        LedEffectSettings settings,
        Action onChanged,
        Action<LedEffectViewModel> onRemove)
        : base(settings, onChanged, onRemove)
    {
        foreach (var stop in RpmGradientStop.Normalize(settings.GradientStops))
        {
            Stops.Add(new RpmGradientStopViewModel(stop, SaveStops, RemoveStop, DuplicateStop));
        }

        _flicker = settings.GradientFlicker;
        _flickerMs = Math.Clamp(
            settings.GradientFlickerMs,
            RpmLedSegment.MinFlickerMs,
            RpmLedSegment.MaxFlickerMs);
        _flickerThresholdPercentText = Math.Clamp(
            settings.GradientFlickerThresholdPercent,
            RpmGradientStop.MinThresholdPercent,
            RpmGradientStop.MaxThresholdPercent).ToString();
        _flickerTimeText = _flickerMs.ToString();

        ReindexStops();
        SaveStops();
        CompleteInitialization();
    }

    [RelayCommand]
    private void AddStop()
    {
        var last = Stops.LastOrDefault();
        var thresholdPercent = last is null
            ? RpmGradientStop.MaxThresholdPercent
            : Math.Clamp(
                (last.ThresholdPercent + RpmGradientStop.MaxThresholdPercent) / 2,
                RpmGradientStop.MinThresholdPercent,
                RpmGradientStop.MaxThresholdPercent);

        Stops.Add(new RpmGradientStopViewModel(
            new RpmGradientStop(thresholdPercent, last?.Color ?? LedColorPalette.Red),
            SaveStops,
            RemoveStop,
            DuplicateStop));

        ReindexStops();
        SaveStops();
    }

    private void DuplicateStop(RpmGradientStopViewModel stop)
    {
        var index = Stops.IndexOf(stop);
        if (index < 0)
        {
            return;
        }

        Stops.Insert(index + 1, new RpmGradientStopViewModel(
            stop.ToModel(),
            SaveStops,
            RemoveStop,
            DuplicateStop));

        ReindexStops();
        SaveStops();
    }

    private void RemoveStop(RpmGradientStopViewModel stop)
    {
        if (Stops.Count <= 1 || !Stops.Remove(stop))
        {
            return;
        }

        ReindexStops();
        SaveStops();
    }

    private void SaveStops()
    {
        Settings.GradientStops = Stops.Select(static stop => stop.ToModel()).ToList();
        Settings.GradientFlicker = Flicker;
        Settings.GradientFlickerThresholdPercent = FlickerThresholdPercent;
        Settings.GradientFlickerMs = FlickerMs;
        NotifyChanged();
    }

    private void ReindexStops()
    {
        for (var i = 0; i < Stops.Count; i++)
        {
            Stops[i].Index = i + 1;
        }
    }

    partial void OnFlickerThresholdPercentTextChanged(string value)
    {
        if (int.TryParse(value, out var percent) &&
            percent is >= RpmGradientStop.MinThresholdPercent and <= RpmGradientStop.MaxThresholdPercent)
        {
            SetError(nameof(FlickerThresholdPercentText), null);
        }
        else
        {
            SetError(
                nameof(FlickerThresholdPercentText),
                $"Enter a whole number between {RpmGradientStop.MinThresholdPercent} and {RpmGradientStop.MaxThresholdPercent}");
        }

        SaveStops();
    }

    partial void OnFlickerChanged(bool value) => SaveStops();

    partial void OnFlickerTimeTextChanged(string value)
    {
        if (int.TryParse(value, out var milliseconds) &&
            milliseconds is >= RpmLedSegment.MinFlickerMs and <= RpmLedSegment.MaxFlickerMs)
        {
            _flickerMs = milliseconds;
            SetError(nameof(FlickerTimeText), null);
        }
        else
        {
            SetError(
                nameof(FlickerTimeText),
                $"Enter a whole number between {RpmLedSegment.MinFlickerMs} and {RpmLedSegment.MaxFlickerMs} ms");
        }

        SaveStops();
    }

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
